using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Library;

namespace ConversorLibros.Web.Services.Kindle;

/// <summary>
/// Sends queued books one at a time. The queue lives in the library database; queued books without an active worker
/// mean that the queue is paused, which is also its state after a restart: starting the application sends nothing.
/// </summary>
public sealed class KindleDeliveryService(
    KindleDeliveryRepository deliveries,
    SqliteLibraryRepository library,
    KindleSettingsStore settings,
    KindleCopyPreparer preparer,
    IKindleMailSender sender,
    ILogger<KindleDeliveryService> logger,
    TimeSpan? pauseBetweenMessages = null) : IAsyncDisposable
{
    private static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(5);

    private const string InterruptedMessage =
        "El envío se interrumpió y no se sabe si el correo llegó a salir. Compruébalo en el Kindle antes de reenviarlo.";

    private const string RestartedMessage = "La cola quedó en pausa al cerrarse la aplicación. Reanúdala para seguir enviando.";
    private const string UnexpectedMessage = "El envío falló por un error inesperado.";

    private readonly TimeSpan _pause = pauseBetweenMessages ?? DefaultPause;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<Guid, Channel<KindleQueueDto>> _subscribers = new();
    private readonly CancellationTokenSource _shutdown = new();
    private Task _worker = Task.CompletedTask;
    private bool _workerActive;
    private string? _pauseReason;
    private string? _recoveredDatabase;
    private long? _lastMessageAt;

    public KindleQueueDto GetQueue()
    {
        lock (_gate)
        {
            RecoverUnsafe();
            return SnapshotUnsafe();
        }
    }

    /// <param name="bookId">Limits the question to one book.</param>
    public bool HasPending(string? bookId = null)
    {
        lock (_gate)
        {
            RecoverUnsafe();
            var pending = deliveries.GetPendingBookIds();
            return bookId is null ? pending.Count > 0 : pending.Contains(bookId);
        }
    }

    /// <summary>Queues books and starts sending, unless the queue was already paused or it is a dry run.</summary>
    public async Task<KindleEnqueueResponse> EnqueueAsync(KindleDeliveryRequest request, CancellationToken ct = default)
    {
        var candidates = new List<(string BookId, string Sha256)>();
        var noEpub = 0;
        await foreach (var book in LoadBooksAsync(request, ct).ConfigureAwait(false))
        {
            if (book is not null && await TryHashAsync(book, ct).ConfigureAwait(false) is { } sha256)
            {
                candidates.Add((book.Id, sha256));
            }
            else
            {
                noEpub++;
            }
        }

        var recipient = settings.GetResponse().KindleAddress;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);
            RecoverUnsafe();

            var pending = deliveries.GetPendingBookIds();
            var wasPaused = !_workerActive && pending.Count > 0;
            var sent = request.Resend ? [] : deliveries.GetSentHashes(recipient);
            var queued = new List<(string BookId, string Sha256)>();
            int alreadyQueued = 0, alreadySent = 0;
            foreach (var candidate in candidates)
            {
                if (pending.Contains(candidate.BookId))
                {
                    alreadyQueued++;
                }
                else if (sent.Contains(candidate.Sha256))
                {
                    alreadySent++;
                }
                else
                {
                    queued.Add(candidate);
                }
            }

            if (queued.Count > 0 && !request.DryRun)
            {
                deliveries.Enqueue(queued, recipient);
                if (!wasPaused)
                {
                    StartWorkerUnsafe();
                }

                BroadcastUnsafe();
            }

            return new KindleEnqueueResponse(queued.Count, alreadySent, alreadyQueued, noEpub);
        }
    }

    /// <summary>Cancels the queued books. The one being sent continues, because its message may already have left.</summary>
    public KindleQueueDto CancelQueued()
    {
        lock (_gate)
        {
            RecoverUnsafe();
            deliveries.CancelQueued();
            _pauseReason = null;
            BroadcastUnsafe();
            return SnapshotUnsafe();
        }
    }

    public KindleQueueDto Resume()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);
            RecoverUnsafe();
            if (deliveries.FindNextQueued() is not null)
            {
                StartWorkerUnsafe();
                BroadcastUnsafe();
            }

            return SnapshotUnsafe();
        }
    }

    /// <summary>Yields the current queue and then every change. A slow reader only gets the latest one.</summary>
    public async IAsyncEnumerable<KindleQueueDto> WatchAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<KindleQueueDto>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_gate)
        {
            RecoverUnsafe();
            _subscribers[id] = channel;
            channel.Writer.TryWrite(SnapshotUnsafe());
        }

        try
        {
            await foreach (var queue in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return queue;
            }
        }
        finally
        {
            _subscribers.TryRemove(id, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task worker;
        lock (_gate)
        {
            worker = _worker;
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
        await worker.ConfigureAwait(false);
    }

    private async IAsyncEnumerable<BookRecord?> LoadBooksAsync(
        KindleDeliveryRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (request.All)
        {
            foreach (var book in await library.ListAllAsync(ct).ConfigureAwait(false))
            {
                yield return book;
            }

            yield break;
        }

        foreach (var id in request.BookIds!.Distinct(StringComparer.Ordinal))
        {
            yield return await library.GetByIdAsync(id, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Hashes the file on disk: the hash in the catalog is outdated until the next library scan.</summary>
    /// <returns><c>null</c> when the book has no readable EPUB.</returns>
    private static async Task<string?> TryHashAsync(BookRecord book, CancellationToken ct)
    {
        if (!book.HasEpub || !File.Exists(book.EpubPath))
        {
            return null;
        }

        // Same modification time: the catalog hash is current, which saves reading the whole library.
        if (book.SourceSha256 is not null && book.EpubLastWriteUtc?.UtcDateTime == File.GetLastWriteTimeUtc(book.EpubPath))
        {
            return book.SourceSha256;
        }

        try
        {
            return await LibraryFolderScanner.ComputeSha256Async(book.EpubPath, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fails the delivery that a previous run left halfway. Done on first use of a database instead of at startup,
    /// so that starting the application does not need the library folder.
    /// </summary>
    private void RecoverUnsafe()
    {
        if (_workerActive || string.Equals(_recoveredDatabase, deliveries.DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        deliveries.FailSending(InterruptedMessage);
        _recoveredDatabase = deliveries.DatabasePath;
    }

    private void StartWorkerUnsafe()
    {
        _pauseReason = null;
        if (!_workerActive)
        {
            _workerActive = true;
            _worker = Task.Run(WorkAsync);
        }
    }

    private async Task WorkAsync()
    {
        string? pauseReason = null;
        try
        {
            while (pauseReason is null)
            {
                (string Id, string BookId) next;
                TimeSpan wait;
                lock (_gate)
                {
                    if (deliveries.FindNextQueued() is not { } found)
                    {
                        // Under the same lock as the query, so that no book is queued behind a worker that is leaving.
                        StopWorkerUnsafe(null);
                        return;
                    }

                    next = found;
                    wait = _lastMessageAt is { } last ? _pause - Stopwatch.GetElapsedTime(last) : TimeSpan.Zero;
                }

                if (wait > TimeSpan.Zero)
                {
                    // Then look again: the book may have been cancelled during the pause.
                    await Task.Delay(wait, _shutdown.Token).ConfigureAwait(false);
                    continue;
                }

                pauseReason = await ProcessAsync(next.Id, next.BookId, _shutdown.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // The application is closing: the remaining books stay queued.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The Kindle queue stopped.");
            pauseReason = UnexpectedMessage;
            _recoveredDatabase = null;
        }

        lock (_gate)
        {
            StopWorkerUnsafe(pauseReason);
        }
    }

    private void StopWorkerUnsafe(string? pauseReason)
    {
        _workerActive = false;
        _pauseReason = pauseReason;
        BroadcastUnsafe();
    }

    /// <returns>The reason to pause the queue, or <c>null</c> to go on with the next book.</returns>
    private async Task<string?> ProcessAsync(string id, string bookId, CancellationToken ct)
    {
        try
        {
            var account = settings.GetAccount();
            var book = await library.GetByIdAsync(bookId, ct).ConfigureAwait(false);
            if (book is not { HasEpub: true } || !File.Exists(book.EpubPath))
            {
                Update(() => deliveries.Finish(id, "failed", "El EPUB del libro ya no existe."));
                return null;
            }

            var sha256 = await LibraryFolderScanner.ComputeSha256Async(book.EpubPath, ct).ConfigureAwait(false);
            using var copy = await preparer.PrepareAsync(book, ct).ConfigureAwait(false);

            var sending = false;
            Update(() => sending = deliveries.TryMarkSending(id, sha256, account.Settings.KindleAddress));
            if (!sending)
            {
                return null;
            }

            try
            {
                await sender.SendAsync(account, book.Title, copy.Path, ct).ConfigureAwait(false);
            }
            finally
            {
                _lastMessageAt = Stopwatch.GetTimestamp();
            }

            Update(() => deliveries.Finish(id, "sent"));
            return null;
        }
        catch (KindleMailException ex) when (
            ex.Failure is KindleMailFailure.NotConfigured or KindleMailFailure.Credentials or KindleMailFailure.Quota
                or KindleMailFailure.Connection or KindleMailFailure.Tls)
        {
            // Every other book would fail for the same reason, so this one also goes back to the queue.
            Update(() => deliveries.Requeue(id));
            return ex.Message;
        }
        catch (KindleMailException ex)
        {
            logger.LogWarning("Kindle delivery {DeliveryId} failed: {Failure}.", id, ex.Failure);
            Update(() => deliveries.Finish(id, ex.Failure == KindleMailFailure.TooLarge ? "too_large" : "failed", ex.Message));

            // An interrupted book may have arrived, so it is not queued again: the user decides.
            return ex.Failure == KindleMailFailure.Interrupted ? ex.Message : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Only affects a book already being sent; one in preparation is still queued and stays so.
            Update(() => deliveries.FailSending(InterruptedMessage));
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Kindle delivery {DeliveryId} failed.", id);
            Update(() => deliveries.Finish(id, "failed", UnexpectedMessage));
            return null;
        }
    }

    private void Update(Action change)
    {
        lock (_gate)
        {
            change();
            BroadcastUnsafe();
        }
    }

    private void BroadcastUnsafe()
    {
        if (_subscribers.IsEmpty)
        {
            return;
        }

        var snapshot = SnapshotUnsafe();
        foreach (var channel in _subscribers.Values)
        {
            channel.Writer.TryWrite(snapshot);
        }
    }

    private KindleQueueDto SnapshotUnsafe()
    {
        var all = deliveries.List();
        if (!all.Any(d => d.Status is "queued" or "sending"))
        {
            return new KindleQueueDto("idle", null, all);
        }

        return _workerActive
            ? new KindleQueueDto("sending", null, all)
            : new KindleQueueDto("paused", _pauseReason ?? RestartedMessage, all);
    }
}

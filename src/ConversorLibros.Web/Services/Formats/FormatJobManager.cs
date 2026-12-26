using System.Collections.Concurrent;
using System.Threading.Channels;
using ConversorLibros.Core.Abstractions;

namespace ConversorLibros.Web.Services.Formats;

public sealed record FormatJobDto(
    string Id,
    string Kind,
    string FileName,
    string? BookId,
    string? Title,
    string Status,
    string? Warning,
    string? Error,
    DateTimeOffset CreatedAt);

public sealed record FormatJobOutcome(string? BookId, string? Title, string? Warning = null);

/// <param name="Key">Identifies the work: a second request with the key of a pending job is not queued.</param>
/// <param name="BookId">Library book the job reads, which cannot be deleted meanwhile.</param>
/// <param name="Cleanup">Runs exactly once, however the job ends. Must not throw.</param>
public sealed record FormatJobRequest(
    string Kind,
    string FileName,
    string Key,
    Func<CancellationToken, Task<FormatJobOutcome>> Run,
    string? BookId = null,
    Action? Cleanup = null);

/// <summary>A job failure whose Spanish message can be shown to the user.</summary>
public sealed class FormatJobException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// In-memory FIFO queue that runs format conversions one at a time, independently of audiobook conversions.
/// </summary>
public sealed class FormatJobManager(ILogger<FormatJobManager> logger) : IAsyncDisposable
{
    private const int MaxFinishedJobs = 50;

    private readonly object _gate = new();
    private readonly List<Job> _jobs = [];
    private readonly ConcurrentDictionary<Guid, Channel<IReadOnlyList<FormatJobDto>>> _subscribers = new();
    private Task _worker = Task.CompletedTask;
    private bool _workerActive;
    private bool _disposed;

    /// <returns><c>false</c> when a pending job already has the same key; <paramref name="job"/> is then that job.</returns>
    public bool TryEnqueue(FormatJobRequest request, out FormatJobDto job)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var pending = _jobs.Find(j => j.IsPending && j.Request.Key == request.Key);
            if (pending is not null)
            {
                job = pending.State;
                return false;
            }

            job = new FormatJobDto(
                Guid.NewGuid().ToString("N")[..12],
                request.Kind,
                request.FileName,
                request.BookId,
                Title: null,
                Status: "queued",
                Warning: null,
                Error: null,
                DateTimeOffset.UtcNow);
            _jobs.Add(new Job(request, job));
            BroadcastUnsafe();

            if (!_workerActive)
            {
                _workerActive = true;
                _worker = Task.Run(WorkAsync);
            }

            return true;
        }
    }

    public IReadOnlyList<FormatJobDto> GetJobs()
    {
        lock (_gate)
        {
            return SnapshotUnsafe();
        }
    }

    public bool HasPending()
    {
        lock (_gate)
        {
            return _jobs.Exists(j => j.IsPending);
        }
    }

    public bool HasPendingForBook(string bookId)
    {
        lock (_gate)
        {
            return _jobs.Exists(j => j.IsPending && j.Request.BookId == bookId);
        }
    }

    /// <summary>Requests cancellation. A running job ends as <c>cancelled</c> once its process has stopped.</summary>
    /// <returns>The current job state, or <c>null</c> when the job is unknown.</returns>
    public FormatJobDto? Cancel(string jobId)
    {
        Job? job;
        bool wasQueued;
        lock (_gate)
        {
            job = _jobs.Find(j => j.State.Id == jobId);
            if (job is null)
            {
                return null;
            }

            wasQueued = job.State.Status == "queued";
            if (wasQueued)
            {
                SetStateUnsafe(job, job.State with { Status = "cancelled" });
            }
        }

        if (wasQueued)
        {
            job.Request.Cleanup?.Invoke();
        }
        else
        {
            // Outside the lock: cancellation callbacks may run job code synchronously.
            job.Cancellation.Cancel();
        }

        lock (_gate)
        {
            return job.State;
        }
    }

    /// <summary>Each message is the full job list, so a slow reader only needs the latest one.</summary>
    public (Guid Id, ChannelReader<IReadOnlyList<FormatJobDto>> Reader) Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<IReadOnlyList<FormatJobDto>>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });

        lock (_gate)
        {
            _subscribers[id] = channel;
            channel.Writer.TryWrite(SnapshotUnsafe());
        }

        return (id, channel.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
        }
    }

    /// <summary>Stops pending jobs so that closing the application leaves no external process or temporary file.</summary>
    public async ValueTask DisposeAsync()
    {
        List<string> pending;
        Task worker;
        lock (_gate)
        {
            _disposed = true;
            pending = _jobs.Where(j => j.IsPending).Select(j => j.State.Id).ToList();
            worker = _worker;
        }

        // Newest first, so that stopping the running job does not start the next one.
        for (var i = pending.Count - 1; i >= 0; i--)
        {
            Cancel(pending[i]);
        }

        await worker.ConfigureAwait(false);
    }

    private async Task WorkAsync()
    {
        while (true)
        {
            Job? job;
            lock (_gate)
            {
                job = _jobs.Find(j => j.State.Status == "queued");
                if (job is null)
                {
                    _workerActive = false;
                    return;
                }

                SetStateUnsafe(job, job.State with { Status = "running" });
            }

            var result = await RunAsync(job).ConfigureAwait(false);
            job.Request.Cleanup?.Invoke();

            lock (_gate)
            {
                SetStateUnsafe(job, result);
                TrimFinishedUnsafe();
            }
        }
    }

    private async Task<FormatJobDto> RunAsync(Job job)
    {
        try
        {
            var outcome = await job.Request.Run(job.Cancellation.Token).ConfigureAwait(false);
            return job.State with
            {
                Status = "completed",
                BookId = outcome.BookId,
                Title = outcome.Title,
                Warning = outcome.Warning,
            };
        }
        catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
        {
            return job.State with { Status = "cancelled" };
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Format job {JobId} failed. {Diagnostics}",
                job.State.Id,
                (ex as EbookConversionException)?.Diagnostics);
            var message = ex is EbookConversionException or FormatJobException
                ? ex.Message
                : "La conversión falló por un error inesperado.";
            return job.State with { Status = "error", Error = message };
        }
    }

    private void SetStateUnsafe(Job job, FormatJobDto state)
    {
        job.State = state;
        BroadcastUnsafe();
    }

    private void TrimFinishedUnsafe()
    {
        var excess = _jobs.Count(j => !j.IsPending) - MaxFinishedJobs;
        while (excess-- > 0)
        {
            _jobs.RemoveAt(_jobs.FindIndex(j => !j.IsPending));
        }
    }

    private void BroadcastUnsafe()
    {
        var snapshot = SnapshotUnsafe();
        foreach (var channel in _subscribers.Values)
        {
            channel.Writer.TryWrite(snapshot);
        }
    }

    private FormatJobDto[] SnapshotUnsafe() => _jobs.Select(j => j.State).ToArray();

    private sealed class Job(FormatJobRequest request, FormatJobDto state)
    {
        public FormatJobRequest Request { get; } = request;

        public CancellationTokenSource Cancellation { get; } = new();

        public FormatJobDto State { get; set; } = state;

        public bool IsPending => State.Status is "queued" or "running";
    }
}

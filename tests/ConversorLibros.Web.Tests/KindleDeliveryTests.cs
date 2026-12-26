using System.Net;
using System.Net.Http.Json;
using System.Text;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services;
using ConversorLibros.Web.Services.Kindle;
using ConversorLibros.Web.Services.Library;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class KindleDeliveryTests : IAsyncLifetime
{
    private const string Url = "/api/kindle/deliveries";

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ConversorLibros.Web.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSender _sender = new();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    private string OutputRoot => Path.Combine(_tempRoot, "out");

    private string CredentialPath => Path.Combine(_tempRoot, "kindle.credential");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempRoot);
        Start();
        Configure();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        await DeleteTempRootAsync();
    }

    [Fact]
    public async Task Selection_IsSentInOrder_OneBookPerMessage()
    {
        await AddBooksAsync(3);

        var result = await EnqueueAsync(new { bookIds = new[] { "b2", "b1", "b3" } });
        var queue = await WaitForStateAsync("idle");

        Assert.Equal(new KindleEnqueueResponse(3, 0, 0, 0), result);
        Assert.Equal(["Book 2", "Book 1", "Book 3"], _sender.Titles);
        Assert.Equal(["epub b2", "epub b1", "epub b3"], _sender.Contents);
        Assert.All(queue.Deliveries, d => Assert.Equal(("sent", true), (d.Status, d.FinishedAt is not null)));
    }

    [Fact]
    public async Task WholeLibrary_QueuesOnlyBooksNotSentYet()
    {
        await AddBooksAsync(10);
        await AddBookAsync("no-epub", hasEpub: false);
        await EnqueueAsync(new { bookIds = new[] { "b1", "b2", "b3", "b4" } });
        await WaitForStateAsync("idle");

        var result = await EnqueueAsync(new { all = true });
        await WaitForStateAsync("idle");

        Assert.Equal(new KindleEnqueueResponse(Queued: 6, AlreadySent: 4, AlreadyQueued: 0, NoEpub: 1), result);
        Assert.Equal(10, _sender.Titles.Distinct().Count());
        Assert.Equal(10, _sender.Titles.Length);
    }

    [Fact]
    public async Task DryRun_CountsWithoutQueuingAnything()
    {
        await AddBooksAsync(3);
        await AddBookAsync("no-epub", hasEpub: false);
        await SendFirstBookAsync();

        var result = await EnqueueAsync(new { all = true, dryRun = true });

        Assert.Equal(new KindleEnqueueResponse(Queued: 2, AlreadySent: 1, AlreadyQueued: 0, NoEpub: 1), result);
        var queue = await WaitForStateAsync("idle");
        Assert.Equal("b1", Assert.Single(queue.Deliveries).BookId);
        Assert.Single(_sender.Titles);
    }

    [Fact]
    public async Task AlreadySent_DependsOnTheFileAndTheRecipient()
    {
        await AddBooksAsync(1);
        await SendFirstBookAsync();
        Assert.Equal(1, (await EnqueueAsync(new { all = true })).AlreadySent);

        // No library scan in between: the catalog still has the previous hash.
        await File.WriteAllTextAsync(EpubPath("b1"), "epub v2");
        Assert.Equal(1, (await EnqueueAsync(new { all = true })).Queued);
        await WaitForStateAsync("idle");

        Configure("other@kindle.com");
        Assert.Equal(1, (await EnqueueAsync(new { all = true })).Queued);
        await WaitForStateAsync("idle");
        Assert.Equal(["reader@kindle.com", "reader@kindle.com", "other@kindle.com"], _sender.Recipients);
    }

    [Fact]
    public async Task Resend_QueuesASentBookAgain()
    {
        await AddBooksAsync(1);
        await SendFirstBookAsync();

        Assert.Equal(1, (await EnqueueAsync(new { bookIds = new[] { "b1" }, resend = true })).Queued);
        await WaitForStateAsync("idle");

        Assert.Equal(2, _sender.Titles.Length);
    }

    [Theory]
    [InlineData(KindleMailFailure.Rejected, "failed")]
    [InlineData(KindleMailFailure.TooLarge, "too_large")]
    public async Task OneBookFails_TheRestIsSent(KindleMailFailure failure, string status)
    {
        await AddBooksAsync(3);
        _sender.OnSend = title => title == "Book 2" ? throw new KindleMailException(failure, "motivo") : Task.CompletedTask;

        await EnqueueAsync(new { all = true });
        var queue = await WaitForStateAsync("idle");

        Assert.Equal(["sent", status, "sent"], Statuses(queue));
        Assert.Equal("motivo", queue.Deliveries.Single(d => d.BookId == "b2").Error);
    }

    [Fact]
    public async Task UnexpectedError_FailsOnlyThatBook()
    {
        await AddBooksAsync(2);
        _sender.OnSend = title => title == "Book 1" ? throw new InvalidOperationException("internal detail") : Task.CompletedTask;

        await EnqueueAsync(new { all = true });
        var queue = await WaitForStateAsync("idle");

        Assert.Equal(["failed", "sent"], Statuses(queue));
        Assert.DoesNotContain("internal detail", queue.Deliveries[0].Error);
    }

    [Theory]
    [InlineData(KindleMailFailure.Quota)]
    [InlineData(KindleMailFailure.Credentials)]
    [InlineData(KindleMailFailure.Connection)]
    [InlineData(KindleMailFailure.Tls)]
    public async Task ServerUnusable_PausesAndLosesNoBook(KindleMailFailure failure)
    {
        await AddBooksAsync(3);
        _sender.OnSend = title => title == "Book 2" ? throw new KindleMailException(failure, "motivo") : Task.CompletedTask;

        await EnqueueAsync(new { all = true });
        var paused = await WaitForStateAsync("paused");

        Assert.Equal("motivo", paused.PauseReason);
        Assert.Equal(["sent", "queued", "queued"], Statuses(paused));

        // Adding books does not resume a paused queue.
        await AddBookAsync("b4");
        Assert.Equal(new KindleEnqueueResponse(1, 1, 2, 0), await EnqueueAsync(new { all = true }));
        Assert.Equal("paused", (await GetQueueAsync()).State);

        _sender.OnSend = _ => Task.CompletedTask;
        await PostAsync("/resume");
        var done = await WaitForStateAsync("idle");
        Assert.All(done.Deliveries, d => Assert.Equal("sent", d.Status));
        Assert.Null(done.PauseReason);
    }

    [Fact]
    public async Task ConnectionLostWhileSending_PausesWithoutResendingThatBook()
    {
        await AddBooksAsync(3);
        _sender.OnSend = title => title == "Book 2"
            ? throw new KindleMailException(KindleMailFailure.Interrupted, "motivo")
            : Task.CompletedTask;

        await EnqueueAsync(new { all = true });
        var paused = await WaitForStateAsync("paused");

        Assert.Equal("motivo", paused.PauseReason);
        Assert.Equal(["sent", "failed", "queued"], Statuses(paused));

        await PostAsync("/resume");
        Assert.Equal(["sent", "failed", "sent"], Statuses(await WaitForStateAsync("idle")));
    }

    [Fact]
    public async Task UnreadableCredential_SendsNothingAndAsksForThePassword()
    {
        await AddBooksAsync(1);
        await File.WriteAllBytesAsync(CredentialPath, [1, 2, 3, 4]);

        await EnqueueAsync(new { all = true });
        var queue = await WaitForStateAsync("paused");

        Assert.Contains("contraseña", queue.PauseReason);
        Assert.Equal(["queued"], Statuses(queue));
        Assert.Empty(_sender.Titles);
    }

    [Fact]
    public async Task Cancel_StopsTheRest_AndKeepsTheBookBeingSent()
    {
        await AddBooksAsync(3);
        var release = BlockSender("Book 1");
        await EnqueueAsync(new { all = true });
        await _sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await PostAsync("/cancel");
        release.SetResult();
        var queue = await WaitForStateAsync("idle");

        Assert.Equal(["sent", "cancelled", "cancelled"], Statuses(queue));
        Assert.Equal(["Book 1"], _sender.Titles);
    }

    [Fact]
    public async Task Restart_KeepsTheQueuePaused_AndFailsTheInterruptedBook()
    {
        await AddBooksAsync(4);
        BlockSender("Book 2");
        await EnqueueAsync(new { all = true });
        await _sender.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await RestartAsync();

        var queue = await GetQueueAsync();
        Assert.Equal("paused", queue.State);
        Assert.NotNull(queue.PauseReason);
        Assert.Equal(["sent", "failed", "queued", "queued"], Statuses(queue));
        Assert.Contains("interrump", queue.Deliveries[1].Error);

        _sender.OnSend = _ => Task.CompletedTask;
        await PostAsync("/resume");
        Assert.Equal(["sent", "failed", "sent", "sent"], Statuses(await WaitForStateAsync("idle")));
        Assert.Equal(["Book 1", "Book 2", "Book 3", "Book 4"], _sender.Titles);
    }

    /// <summary>A killed process cannot update its row, unlike the orderly stop of the test above.</summary>
    [Fact]
    public async Task Crash_WhileSending_IsRecoveredAsFailed()
    {
        await AddBooksAsync(1);
        await SendFirstBookAsync();
        using (var connection = _factory.Services.GetRequiredService<ILibraryContext>().OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE kindle_deliveries SET status = 'sending', finished_at = NULL;";
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        await RestartAsync();

        // The first request after the restart may be any of them, not only the queue one.
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync("/api/library/b1")).StatusCode);
    }

    [Fact]
    public async Task PendingDeliveries_BlockDeletingTheBookAndMovingTheLibrary()
    {
        await AddBooksAsync(2);
        _sender.OnSend = _ => throw new KindleMailException(KindleMailFailure.Quota, "motivo");
        await EnqueueAsync(new { bookIds = new[] { "b1" } });
        await WaitForStateAsync("paused");
        var moved = Settings() with { OutputRoot = Path.Combine(_tempRoot, "moved") };

        Assert.Equal(HttpStatusCode.Conflict, (await _client.DeleteAsync("/api/library/b1")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync("/api/library/b2")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PutAsJsonAsync("/api/settings", moved)).StatusCode);

        await PostAsync("/cancel");
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync("/api/settings", moved)).StatusCode);
    }

    [Fact]
    public async Task NotConfigured_Returns400PointingToSettings()
    {
        await AddBooksAsync(1);
        File.Delete(CredentialPath);

        using var response = await _client.PostAsJsonAsync(Url, new { all = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Ajustes", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        Assert.Empty((await GetQueueAsync()).Deliveries);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"bookIds":[]}""")]
    [InlineData("""{"bookIds":["b1"],"all":true}""")]
    [InlineData("""{"all":true,"resend":true}""")]
    public async Task AmbiguousRequest_Returns400(string json)
    {
        await AddBooksAsync(1);

        using var response = await _client.PostAsync(Url, new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await GetQueueAsync()).Deliveries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/resume")]
    [InlineData("/cancel")]
    public async Task NonJsonPost_IsRejectedAndChangesNothing(string action)
    {
        await AddBooksAsync(1);
        _sender.OnSend = _ => throw new KindleMailException(KindleMailFailure.Quota, "motivo");
        await EnqueueAsync(new { all = true });
        await WaitForStateAsync("paused");

        using var form = await _client.PostAsync(Url + action, new StringContent("""{"all":true}""", Encoding.UTF8, "text/plain"));
        using var empty = await _client.PostAsync(Url + action, null);

        Assert.False(form.IsSuccessStatusCode);
        Assert.False(empty.IsSuccessStatusCode);
        Assert.Equal(["queued"], Statuses(await GetQueueAsync()));
        Assert.Single(_sender.Titles);
    }

    [Fact]
    public async Task ConsecutiveMessages_ArePaced_AlsoAcrossRequests()
    {
        var pause = TimeSpan.FromMilliseconds(400);
        await RestartAsync(pause);
        await AddBooksAsync(3);

        await EnqueueAsync(new { bookIds = new[] { "b1", "b2" } });
        await WaitForStateAsync("idle");
        await EnqueueAsync(new { bookIds = new[] { "b3" } });
        await WaitForStateAsync("idle");

        var times = _sender.Times;
        Assert.Equal(3, times.Length);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= pause * 0.9));
    }

    [Fact]
    public async Task Events_StreamTheQueueUntilItEnds()
    {
        await AddBooksAsync(1);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await _client.GetAsync(Url + "/events", HttpCompletionOption.ResponseHeadersRead, limit.Token);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(limit.Token));
        Assert.Equal("event: deliveries", await reader.ReadLineAsync(limit.Token));
        Assert.Contains("\"state\":\"idle\"", await reader.ReadLineAsync(limit.Token));

        await EnqueueAsync(new { all = true });

        while (!(await reader.ReadLineAsync(limit.Token))!.Contains("\"status\":\"sent\""))
        {
        }
    }

    private void Start(TimeSpan pause = default)
    {
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        var store = new JsonSettingsStore(settingsPath);
        if (!File.Exists(settingsPath))
        {
            store.Save(Settings());
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(store);
            services.AddSingleton<IKindleMailSender>(_sender);
            services.AddSingleton(new KindleCredentialStore(CredentialPath));
            services.AddSingleton(sp => new KindleSettingsStore(
                sp.GetRequiredService<KindleCredentialStore>(), Path.Combine(_tempRoot, "kindle.json")));
            services.AddSingleton(new KindleCopyPreparer(() => null, NullLogger<KindleCopyPreparer>.Instance));
            services.AddSingleton(sp => new KindleDeliveryService(
                sp.GetRequiredService<KindleDeliveryRepository>(),
                sp.GetRequiredService<SqliteLibraryRepository>(),
                sp.GetRequiredService<KindleSettingsStore>(),
                sp.GetRequiredService<KindleCopyPreparer>(),
                _sender,
                NullLogger<KindleDeliveryService>.Instance,
                pause));
        }));
        _client = _factory.CreateClient();
    }

    /// <summary>Retries briefly: other programs, such as an antivirus, may be reading the files just written.</summary>
    private async Task DeleteTempRootAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is (IOException or UnauthorizedAccessException))
            {
                await Task.Delay(100);
            }
        }
    }

    private async Task RestartAsync(TimeSpan pause = default)
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Start(pause);
    }

    private WebSettings Settings() => new(
        PiperModelDir: "",
        OutputRoot: OutputRoot,
        OllamaUrl: JsonSettingsStore.DefaultOllamaUrl,
        OllamaModel: JsonSettingsStore.DefaultOllamaModel,
        FfmpegOverride: "",
        BooksRoot: _tempRoot);

    private void Configure(string kindleAddress = "reader@kindle.com") =>
        Assert.Null(_factory.Services.GetRequiredService<KindleSettingsStore>().Save(new KindleSettingsRequest
        {
            KindleAddress = kindleAddress,
            SenderAddress = "me@example.com",
            SmtpHost = "smtp.example.com",
            SmtpPort = 465,
            Security = "ssl",
            UserName = "me",
            Password = "secret",
        }));

    private string EpubPath(string id) => Path.Combine(_tempRoot, id + ".epub");

    private async Task AddBooksAsync(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            await AddBookAsync($"b{i}");
        }
    }

    private async Task AddBookAsync(string id, bool hasEpub = true)
    {
        if (hasEpub)
        {
            await File.WriteAllTextAsync(EpubPath(id), "epub " + id);
        }

        await _factory.Services.GetRequiredService<SqliteLibraryRepository>().UpsertBookAsync(
            new BookRecord { Id = id, Title = "Book " + id[1..], HasEpub = hasEpub, EpubPath = hasEpub ? EpubPath(id) : null },
            []);
    }

    private TaskCompletionSource BlockSender(string blockedTitle)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sender.OnSend = title =>
        {
            if (title != blockedTitle)
            {
                return Task.CompletedTask;
            }

            _sender.Started.TrySetResult();
            return release.Task;
        };
        return release;
    }

    private async Task SendFirstBookAsync()
    {
        Assert.Equal(1, (await EnqueueAsync(new { bookIds = new[] { "b1" } })).Queued);
        await WaitForStateAsync("idle");
    }

    private async Task<KindleEnqueueResponse> EnqueueAsync(object request)
    {
        using var response = await _client.PostAsJsonAsync(Url, request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<KindleEnqueueResponse>())!;
    }

    private async Task PostAsync(string action)
    {
        using var response = await _client.PostAsJsonAsync(Url + action, new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<KindleQueueDto> GetQueueAsync() => (await _client.GetFromJsonAsync<KindleQueueDto>(Url))!;

    private async Task<KindleQueueDto> WaitForStateAsync(string state)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var queue = await GetQueueAsync();
            if (queue.State == state)
            {
                return queue;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Queue still '{queue.State}'.");
            await Task.Delay(20);
        }
    }

    private static string[] Statuses(KindleQueueDto queue) => queue.Deliveries.Select(d => d.Status).ToArray();

    private sealed class FakeSender : IKindleMailSender
    {
        private readonly List<(string Title, string Recipient, string Content, DateTime Time)> _messages = [];

        public Func<string, Task> OnSend { get; set; } = _ => Task.CompletedTask;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string[] Titles => _messages.Select(m => m.Title).ToArray();

        public string[] Recipients => _messages.Select(m => m.Recipient).ToArray();

        public string[] Contents => _messages.Select(m => m.Content).ToArray();

        public DateTime[] Times => _messages.Select(m => m.Time).ToArray();

        public Task TestConnectionAsync(KindleAccount account, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Deliveries must not test the connection.");

        public async Task SendAsync(KindleAccount account, string title, string epubPath, CancellationToken cancellationToken = default)
        {
            var content = await File.ReadAllTextAsync(epubPath, cancellationToken);
            _messages.Add((title, account.Settings.KindleAddress, content, DateTime.UtcNow));
            await OnSend(title).WaitAsync(cancellationToken);
        }
    }
}

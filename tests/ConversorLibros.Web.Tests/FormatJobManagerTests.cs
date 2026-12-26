using ConversorLibros.Core.Abstractions;
using ConversorLibros.Web.Services.Formats;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ConversorLibros.Web.Tests;

public sealed class FormatJobManagerTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Jobs_RunOneAtATimeInOrder_AndSurviveAFailure()
    {
        await using var manager = CreateManager();
        var release = new TaskCompletionSource();
        var order = new List<string>();

        manager.TryEnqueue(Request("a", async _ => { await release.Task; order.Add("a"); throw new EbookConversionException(EbookConversionFailure.TimedOut, "Tiempo agotado."); }), out var a);
        manager.TryEnqueue(Request("b", _ => { order.Add("b"); return Task.CompletedTask; }), out var b);
        await WaitForAsync(manager, a.Id, "running");
        Assert.Equal("queued", Get(manager, b.Id).Status);

        release.SetResult();
        await WaitForAsync(manager, b.Id, "completed");

        Assert.Equal(["a", "b"], order);
        Assert.Equal("error", Get(manager, a.Id).Status);
        Assert.Equal("Tiempo agotado.", Get(manager, a.Id).Error);
        Assert.False(manager.HasPending());
    }

    [Fact]
    public async Task UnexpectedError_HidesInternalMessage()
    {
        await using var manager = CreateManager();
        manager.TryEnqueue(Request("a", _ => throw new InvalidOperationException("internal detail")), out var job);

        await WaitForAsync(manager, job.Id, "error");

        Assert.DoesNotContain("internal detail", Get(manager, job.Id).Error);
    }

    [Fact]
    public async Task Cancel_QueuedJob_NeverRunsAndCleansUp()
    {
        await using var manager = CreateManager();
        var ran = false;
        var cleaned = false;
        manager.TryEnqueue(Request("a", ct => Task.Delay(Timeout.Infinite, ct)), out var running);
        manager.TryEnqueue(Request("b", _ => { ran = true; return Task.CompletedTask; }) with { Cleanup = () => cleaned = true }, out var queued);

        Assert.Equal("cancelled", manager.Cancel(queued.Id)?.Status);
        Assert.True(cleaned);

        await WaitForAsync(manager, running.Id, "running");
        manager.Cancel(running.Id);
        await WaitForAsync(manager, running.Id, "cancelled");
        Assert.False(ran);
        Assert.Null(manager.Cancel("unknown"));
    }

    [Fact]
    public async Task TryEnqueue_SamePendingKey_ReturnsExistingJobUntilItFinishes()
    {
        await using var manager = CreateManager();
        var release = new TaskCompletionSource();
        Assert.True(manager.TryEnqueue(Request("a", _ => release.Task), out var first));

        Assert.False(manager.TryEnqueue(Request("a", _ => Task.CompletedTask), out var repeated));
        Assert.Equal(first.Id, repeated.Id);

        release.SetResult();
        await WaitForAsync(manager, first.Id, "completed");
        Assert.True(manager.TryEnqueue(Request("a", _ => Task.CompletedTask), out _));
    }

    [Fact]
    public async Task Dispose_CancelsRunningAndQueuedJobs()
    {
        var manager = CreateManager();
        var cleaned = 0;
        manager.TryEnqueue(Request("a", ct => Task.Delay(Timeout.Infinite, ct)) with { Cleanup = () => cleaned++ }, out var a);
        manager.TryEnqueue(Request("b", _ => Task.CompletedTask) with { Cleanup = () => cleaned++ }, out var b);

        await manager.DisposeAsync().AsTask().WaitAsync(Limit);

        Assert.Equal("cancelled", Get(manager, a.Id).Status);
        Assert.Equal("cancelled", Get(manager, b.Id).Status);
        Assert.Equal(2, cleaned);
    }

    private static FormatJobManager CreateManager() => new(NullLogger<FormatJobManager>.Instance);

    private static FormatJobRequest Request(string key, Func<CancellationToken, Task> run) =>
        new("test", key + ".pdf", key, async ct =>
        {
            await run(ct);
            return new FormatJobOutcome("book-" + key, key);
        });

    private static FormatJobDto Get(FormatJobManager manager, string id) => manager.GetJobs().Single(j => j.Id == id);

    private static async Task WaitForAsync(FormatJobManager manager, string id, string status)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (Get(manager, id).Status != status)
        {
            Assert.True(DateTime.UtcNow < deadline, $"Job is '{Get(manager, id).Status}', expected '{status}'.");
            await Task.Delay(20);
        }
    }
}

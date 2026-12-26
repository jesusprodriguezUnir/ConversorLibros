using System.Text.Json;
using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Formats;

namespace ConversorLibros.Web.Endpoints;

public static class FormatEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapFormatEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/formats");

        group.MapGet("/jobs", (FormatJobManager jobs) => Results.Ok(jobs.GetJobs()));

        group.MapPost("/jobs/{jobId}/cancel", (string jobId, FormatJobManager jobs) =>
            jobs.Cancel(jobId) is { } job
                ? Results.Accepted("/api/formats/jobs", job)
                : Results.NotFound(new ErrorResponse("Trabajo no encontrado.")));

        // Every "jobs" event carries the full list, starting with the current one.
        group.MapGet("/events", async (HttpContext context, FormatJobManager jobs, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.Connection = "keep-alive";
            context.Response.ContentType = "text/event-stream";

            var (id, reader) = jobs.Subscribe();
            try
            {
                await foreach (var snapshot in reader.ReadAllAsync(ct))
                {
                    var json = JsonSerializer.Serialize(snapshot, JsonOptions);
                    await context.Response.WriteAsync($"event: jobs\ndata: {json}\n\n", ct);
                    await context.Response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Client disconnected.
            }
            finally
            {
                jobs.Unsubscribe(id);
            }
        });

        return app;
    }
}

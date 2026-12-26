using ConversorLibros.Web.Models;
using ConversorLibros.Web.Services.Kindle;

namespace ConversorLibros.Web.Endpoints;

public static class KindleEndpoints
{
    public static IEndpointRouteBuilder MapKindleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/kindle");

        group.MapGet("/settings", (KindleSettingsStore store) => Results.Ok(store.GetResponse()));

        group.MapPut("/settings", (KindleSettingsRequest request, KindleSettingsStore store) =>
            store.Save(request) is { } error
                ? Results.BadRequest(new ErrorResponse(error))
                : Results.Ok(store.GetResponse()));

        group.MapPost("/test", async (KindleSettingsStore store, IKindleMailSender sender, CancellationToken ct) =>
        {
            try
            {
                await sender.TestConnectionAsync(store.GetAccount(), ct);
                return Results.Ok(new KindleTestResponse(true, "Conexión correcta. No se ha enviado ningún mensaje."));
            }
            catch (KindleMailException ex)
            {
                return Results.Ok(new KindleTestResponse(false, ex.Message));
            }
        });

        var deliveries = group.MapGroup("/deliveries");

        deliveries.MapGet("/", (KindleDeliveryService service) => Results.Ok(service.GetQueue()));

        // Every "deliveries" event carries the full queue, starting with the current one.
        deliveries.MapGet("/events", (KindleDeliveryService service, CancellationToken ct) =>
            TypedResults.ServerSentEvents(service.WatchAsync(ct), "deliveries"));

        // Requiring JSON makes browsers block these requests when they come from another site.
        var actions = deliveries.MapGroup("").AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.HasJsonContentType()
                ? await next(context)
                : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));

        actions.MapPost("/", async (
            KindleDeliveryRequest request,
            KindleSettingsStore settings,
            KindleDeliveryService service,
            CancellationToken ct) =>
        {
            var hasBooks = request.BookIds is { Count: > 0 };
            if (hasBooks == request.All || (request.All && request.Resend))
            {
                return Results.BadRequest(new ErrorResponse("Indica los libros que quieres enviar o la biblioteca completa."));
            }

            if (!settings.GetResponse().IsConfigured)
            {
                return Results.BadRequest(new ErrorResponse(KindleSettingsStore.NotConfiguredMessage));
            }

            return Results.Accepted("/api/kindle/deliveries", await service.EnqueueAsync(request, ct));
        });

        actions.MapPost("/cancel", (KindleDeliveryService service) => Results.Ok(service.CancelQueued()));

        actions.MapPost("/resume", (KindleDeliveryService service) => Results.Ok(service.Resume()));

        return app;
    }
}

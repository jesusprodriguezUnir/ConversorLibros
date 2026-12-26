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

        return app;
    }
}

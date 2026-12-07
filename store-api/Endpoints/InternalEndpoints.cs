using System.Security.Cryptography;
using System.Text;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class InternalEndpoints
{
    public static IEndpointRouteBuilder MapInternalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/internal/catalog", async (
            HttpContext context,
            ProductService products,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            RequireServiceToken(context, configuration["Store:EventsToken"]);
            return Results.Ok(await products.CatalogSnapshotAsync(cancellationToken));
        });
        return endpoints;
    }

    private static void RequireServiceToken(HttpContext context, string? expectedToken)
    {
        var receivedToken = context.Request.Headers["X-Service-Token"].FirstOrDefault();
        if (string.IsNullOrEmpty(expectedToken) || string.IsNullOrEmpty(receivedToken) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedToken), Encoding.UTF8.GetBytes(receivedToken)))
        {
            throw new StoreException(401, "invalid_service_token", "Service authentication failed.");
        }
    }
}

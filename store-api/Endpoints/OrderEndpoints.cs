using SmartStore.Api.Models;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/checkout", async (
            CheckoutRequest request,
            HttpContext context,
            AuthService auth,
            OrderService orders,
            CancellationToken cancellationToken) =>
        {
            var user = await RequireUserAsync(context, auth);
            var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty;
            var result = await orders.CheckoutAsync(user, key, request, cancellationToken);
            if (result.PaymentFailed)
            {
                return Results.Json(new ApiError("payment_declined", result.Error!), statusCode: 402);
            }

            return Results.Created($"/api/orders/{result.Order!.Id}", result.Order);
        });

        endpoints.MapGet("/api/orders", async (
            HttpContext context,
            AuthService auth,
            OrderService orders,
            CancellationToken cancellationToken) =>
        {
            var user = await RequireUserAsync(context, auth);
            var pageValue = context.Request.Query["page"].FirstOrDefault();
            var page = string.IsNullOrEmpty(pageValue)
                ? 1
                : int.TryParse(pageValue, out var parsed)
                    ? parsed
                    : throw new StoreException(400, "invalid_page", "Page must be a number.");
            return Results.Ok(await orders.ListAsync(user.Id, page, cancellationToken));
        });

        endpoints.MapGet("/api/orders/{orderId:guid}", async (
            Guid orderId,
            HttpContext context,
            AuthService auth,
            OrderService orders,
            CancellationToken cancellationToken) =>
        {
            var user = await RequireUserAsync(context, auth);
            return Results.Ok(await orders.GetAsync(user.Id, orderId, cancellationToken));
        });
        return endpoints;
    }

    private static async Task<User> RequireUserAsync(HttpContext context, AuthService auth)
    {
        var user = await auth.CurrentUserAsync(context);
        return user ?? throw new StoreException(401, "unauthenticated", "Sign in to continue.");
    }
}

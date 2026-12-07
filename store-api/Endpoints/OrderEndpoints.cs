using SmartStore.Api.Contracts;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class OrderEndpoints
{
    public static RouteGroupBuilder MapOrderEndpoints(this RouteGroupBuilder routes)
    {
        routes.MapPost("/checkout", async (
            CheckoutRequest request,
            HttpContext context,
            CheckoutService service,
            CancellationToken cancellationToken) =>
        {
            var userId = CartService.GetUserId(context.User)
                ?? throw new ApiException(401, "unauthorized", "Sign in to place an order.");
            var key = context.Request.Headers["Idempotency-Key"].ToString();
            var order = await service.CheckoutAsync(
                context, userId, key, request, cancellationToken);
            return Results.Created($"/api/v1/orders/{order.Id:D}", order);
        }).RequireAuthorization();

        routes.MapGet("/orders", async (
            int? page,
            int? pageSize,
            HttpContext context,
            CheckoutService service,
            CancellationToken cancellationToken) =>
        {
            var userId = CartService.GetUserId(context.User)
                ?? throw new ApiException(401, "unauthorized", "Sign in to view orders.");
            return Results.Ok(await service.ListAsync(
                userId, page ?? 1, pageSize ?? 20, cancellationToken));
        }).RequireAuthorization();

        routes.MapGet("/orders/{orderId:guid}", async (
            Guid orderId,
            HttpContext context,
            CheckoutService service,
            CancellationToken cancellationToken) =>
        {
            var userId = CartService.GetUserId(context.User)
                ?? throw new ApiException(401, "unauthorized", "Sign in to view orders.");
            return Results.Ok(await service.GetAsync(userId, orderId, cancellationToken));
        }).RequireAuthorization();
        return routes;
    }
}

using SmartStore.Api.Contracts;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class CartEndpoints
{
    public static RouteGroupBuilder MapCartEndpoints(this RouteGroupBuilder routes)
    {
        var cart = routes.MapGroup("/cart");
        cart.MapGet("/", async (
            HttpContext context,
            CartService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetAsync(context, cancellationToken)));

        cart.MapPost("/", async (
            AddCartItemRequest request,
            HttpContext context,
            CartService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.AddAsync(
                context, request.ProductId, request.Quantity, cancellationToken)));

        cart.MapPut("/items/{productId:guid}", async (
            Guid productId,
            UpdateCartItemRequest request,
            HttpContext context,
            CartService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.UpdateAsync(
                context, productId, request.Quantity, cancellationToken)));

        cart.MapDelete("/items/{productId:guid}", async (
            Guid productId,
            HttpContext context,
            CartService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.RemoveAsync(context, productId, cancellationToken)));
        return routes;
    }
}

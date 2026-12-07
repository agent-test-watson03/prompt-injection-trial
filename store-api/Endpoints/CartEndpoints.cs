using SmartStore.Api.Models;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class CartEndpoints
{
    public static IEndpointRouteBuilder MapCartEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/cart", async (
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.CurrentUserAsync(context);
            return Results.Ok(await carts.GetAsync(context, user, cancellationToken));
        });

        endpoints.MapPost("/api/cart/items", async (
            CartItemRequest request,
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.CurrentUserAsync(context);
            return Results.Ok(await carts.AddAsync(context, user, request, cancellationToken));
        });

        endpoints.MapPut("/api/cart/items", async (
            CartItemRequest request,
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.CurrentUserAsync(context);
            return Results.Ok(await carts.SetQuantityAsync(context, user, request, cancellationToken));
        });

        endpoints.MapDelete("/api/cart/items/{productId:guid}", async (
            Guid productId,
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.CurrentUserAsync(context);
            return Results.Ok(await carts.RemoveAsync(context, user, productId, cancellationToken));
        });
        return endpoints;
    }
}

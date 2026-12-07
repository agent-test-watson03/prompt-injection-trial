using SmartStore.Api.Models;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/auth").UseAuthenticationLimit();
        group.MapPost("/register", async (
            CredentialsRequest request,
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.RegisterAsync(context, request);
            await carts.MergeGuestCartAsync(context, user, cancellationToken);
            return Results.Created("/api/auth/me", AuthService.ToDto(user));
        });

        group.MapPost("/login", async (
            CredentialsRequest request,
            HttpContext context,
            AuthService auth,
            CartService carts,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.SignInAsync(context, request);
            await carts.MergeGuestCartAsync(context, user, cancellationToken);
            return Results.Ok(AuthService.ToDto(user));
        });

        group.MapGet("/me", async (
            HttpContext context,
            AuthService auth,
            CancellationToken cancellationToken) =>
        {
            var user = await auth.CurrentUserAsync(context);
            return user is null
                ? Results.Unauthorized()
                : Results.Ok(AuthService.ToDto(user));
        });

        group.MapPost("/logout", async (
            HttpContext context,
            AuthService auth,
            CancellationToken cancellationToken) =>
        {
            await auth.SignOutAsync(context);
            return Results.NoContent();
        });
        return endpoints;
    }
}

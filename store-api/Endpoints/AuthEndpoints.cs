using System.Security.Claims;
using SmartStore.Api.Contracts;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder routes)
    {
        var auth = routes.MapGroup("/auth");
        auth.MapPost("/register", async (
            CredentialsRequest request,
            HttpContext context,
            AuthService service,
            CancellationToken cancellationToken) =>
        {
            var user = await service.RegisterAsync(context, request, cancellationToken);
            return Results.Created("/api/v1/auth/me", user);
        }).RequireRateLimiting("auth");

        auth.MapPost("/login", async (
            CredentialsRequest request,
            HttpContext context,
            AuthService service,
            CancellationToken cancellationToken) =>
        {
            var user = await service.LoginAsync(context, request, cancellationToken);
            return Results.Ok(user);
        }).RequireRateLimiting("auth");

        auth.MapPost("/logout", (HttpContext context, AuthService service) =>
        {
            service.Logout(context);
            return Results.NoContent();
        });

        auth.MapGet("/me", async (
            ClaimsPrincipal principal,
            AuthService service,
            CancellationToken cancellationToken) =>
        {
            var user = await service.CurrentAsync(principal, cancellationToken);
            return user is null ? Results.Unauthorized() : Results.Ok(user);
        }).RequireAuthorization();
        return routes;
    }
}

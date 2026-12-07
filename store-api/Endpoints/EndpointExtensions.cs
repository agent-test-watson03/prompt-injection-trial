using Microsoft.AspNetCore.RateLimiting;

namespace SmartStore.Api.Endpoints;

public static class EndpointExtensions
{
    public static RouteGroupBuilder UseAuthenticationLimit(this RouteGroupBuilder group) =>
        group.RequireRateLimiting("auth");
}

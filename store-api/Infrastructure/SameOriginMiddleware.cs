namespace SmartStore.Api.Infrastructure;

public sealed class SameOriginMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private readonly string allowedOrigin = configuration["Web:Origin"] ?? "http://localhost:3000";

    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        var changesState = HttpMethods.IsPost(method) || HttpMethods.IsPut(method)
            || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);
        if (!changesState)
        {
            await next(context);
            return;
        }

        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        var origin = context.Request.Headers["Origin"].ToString();
        if (string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(origin) && !string.Equals(
                origin.TrimEnd('/'), allowedOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { code = "origin_rejected", message = "Request origin is not allowed." });
            return;
        }

        await next(context);
    }
}

using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Endpoints;
using SmartStore.Api.Migrations;
using SmartStore.Api.Models;
using SmartStore.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Store")
    ?? throw new InvalidOperationException("ConnectionStrings:Store must be configured.");
var webOrigin = builder.Configuration["Store:WebOrigin"] ?? "http://localhost:3000";

builder.Services.AddDbContext<StoreDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddHttpClient<PurchaseEventPublisher>((services, client) =>
{
    var baseUrl = services.GetRequiredService<IConfiguration>()["Events:BaseUrl"];
    if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
    {
        client.BaseAddress = uri;
    }

    client.Timeout = TimeSpan.FromMilliseconds(250);
});
builder.Services.AddOpenApi();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(webOrigin).AllowCredentials().WithMethods("GET", "POST", "PUT", "DELETE")
        .WithHeaders("Content-Type", "Idempotency-Key", "X-Service-Token")));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0,
            AutoReplenishment = true,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
});

var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    context.Response.ContentType = "application/json";
    if (exception is StoreException storeException)
    {
        context.Response.StatusCode = storeException.StatusCode;
        await context.Response.WriteAsJsonAsync(new ApiError(storeException.Code, storeException.Message));
        return;
    }

    app.Logger.LogError(exception, "Unhandled Store API request failure.");
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new ApiError("internal_error", "The request could not be completed."));
}));
app.UseRouting();
app.UseCors();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) ||
        HttpMethods.IsOptions(context.Request.Method))
    {
        await next();
        return;
    }

    var fetchSite = context.Request.Headers["Sec-Fetch-Site"].FirstOrDefault();
    if (fetchSite is "cross-site")
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ApiError("cross_site_request", "Cross-site changes are blocked."));
        return;
    }

    var origin = context.Request.Headers.Origin.FirstOrDefault();
    if (origin is not null &&
        !string.Equals(origin, webOrigin, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ApiError("invalid_origin", "This request origin is not allowed."));
        return;
    }

    await next();
});

using (var scope = app.Services.CreateScope())
{
    var database = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
    await StoreMigrationRunner.MigrateAsync(database, CancellationToken.None);
    if (builder.Configuration.GetValue<bool>("Store:SeedOnStartup") || args.Contains("--seed", StringComparer.Ordinal))
    {
        await SeedData.RunAsync(database, scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(),
            builder.Configuration, CancellationToken.None);
    }
}

if (args.Contains("--seed", StringComparer.Ordinal))
{
    return;
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
app.MapGet("/health", async (StoreDbContext database, CancellationToken cancellationToken) =>
{
    await database.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
    return Results.Ok(new { status = "healthy" });
});
app.MapAuthEndpoints();
app.MapProductEndpoints();
app.MapCartEndpoints();
app.MapOrderEndpoints();
app.MapInternalEndpoints();
await app.RunAsync();

public partial class Program;

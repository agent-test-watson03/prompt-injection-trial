using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using store_api.Contracts;
using store_api.Data;
using store_api.Domain;
using store_api.Services;

var builder = WebApplication.CreateBuilder(args);
var allowedOrigin = Environment.GetEnvironmentVariable("ALLOWED_ORIGIN") ?? "http://localhost:3000";
var connectionString = Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? builder.Configuration.GetConnectionString("Store")
    ?? throw new InvalidOperationException("Set DATABASE_URL before starting store-api.");

builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:5000");
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<SeedData>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddHttpClient("events", client =>
{
    client.BaseAddress = new Uri(Environment.GetEnvironmentVariable("EVENTS_URL") ?? "http://127.0.0.1:9000");
    client.Timeout = TimeSpan.FromSeconds(1.5);
});
builder.Services.AddCors(options => options.AddPolicy("storefront", policy => policy
    .WithOrigins(allowedOrigin)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "smart_store_session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options => options.AddPolicy("auth", context =>
    RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        })));

var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var statusCode = exception switch
    {
        StoreException storeException => storeException.StatusCode,
        DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError
    };
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("StoreApi");
    if (statusCode >= 500) logger.LogError(exception, "Store API request failed.");
    context.Response.StatusCode = statusCode;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsJsonAsync(new ProblemDetails
    {
        Status = statusCode,
        Title = statusCode switch
        {
            400 => "Invalid request",
            401 => "Authentication required",
            403 => "Access denied",
            404 => "Not found",
            409 => "Request conflict",
            402 => "Payment declined",
            _ => "The request could not be completed"
        },
        Detail = statusCode >= 500 ? "Try again shortly." : exception?.Message
    });
}));
app.UseCors("storefront");
app.Use(async (context, next) =>
{
    var isMutation = context.Request.Method is "POST" or "PUT" or "PATCH" or "DELETE";
    if (isMutation && !context.Request.Path.StartsWithSegments("/api/internal") &&
        context.Request.Headers.Origin.Count > 0 && context.Request.Headers.Origin != allowedOrigin)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = 403,
            Title = "Request origin is not allowed"
        });
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (args.Contains("--seed", StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await database.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<SeedData>().RunAsync(CancellationToken.None);
    return;
}

app.MapGet("/health", async (AppDbContext database, ILoggerFactory loggerFactory, CancellationToken cancellationToken) =>
{
    try
    {
        return await database.Database.CanConnectAsync(cancellationToken)
            ? Results.Ok(new { status = "ok", database = "available" })
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception exception)
    {
        loggerFactory.CreateLogger("Health").LogWarning(exception, "Database health check failed.");
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapGet("/api/categories", async (ProductService products, CancellationToken cancellationToken) =>
    Results.Ok(await products.CategoriesAsync(cancellationToken)));

app.MapGet("/api/products", async (
    string? q, string? category, long? minPriceMinor, long? maxPriceMinor,
    string? sort, int? page, int? limit, ProductService products, CancellationToken cancellationToken) =>
{
    var pageNumber = page ?? 1;
    var pageSize = limit ?? 20;
    if ((q?.Length ?? 0) > 120 || pageNumber < 1 || pageSize is < 1 or > 50 ||
        minPriceMinor < 0 || maxPriceMinor < 0 ||
        (minPriceMinor is not null && maxPriceMinor is not null && minPriceMinor > maxPriceMinor))
        throw new StoreException(400, "Use page >= 1, limit 1–50, and a valid price range.");
    Guid? categoryId = null;
    if (!string.IsNullOrWhiteSpace(category) && !Guid.TryParse(category, out var parsedCategory))
        throw new StoreException(400, "Category must be a valid identifier.");
    else if (!string.IsNullOrWhiteSpace(category))
        categoryId = Guid.Parse(category);
    return Results.Ok(await products.SearchAsync(q, categoryId, minPriceMinor, maxPriceMinor,
        sort, pageNumber, pageSize, cancellationToken));
});
app.MapGet("/api/products/{productId:guid}", async (Guid productId, ProductService products, CancellationToken cancellationToken) =>
{
    var product = await products.GetAsync(productId, cancellationToken);
    return product is null ? Results.NotFound() : Results.Ok(product);
});

app.MapPost("/api/auth/register", async (
    RegisterRequest request, AuthService auth, CartService carts, HttpContext context, CancellationToken cancellationToken) =>
{
    var user = await auth.RegisterAsync(request.Email, request.Password, request.Name, cancellationToken);
    await carts.MergeGuestCartAsync(user.Id, GetGuestId(context), cancellationToken);
    await SignInAsync(context, user);
    return Results.Created("/api/auth/me", new { user.Id, user.Email, user.Name, user.Role });
}).RequireRateLimiting("auth");
app.MapPost("/api/auth/login", async (
    LoginRequest request, AuthService auth, CartService carts, HttpContext context, CancellationToken cancellationToken) =>
{
    var user = await auth.ValidateLoginAsync(request.Email, request.Password, cancellationToken);
    var guestId = GetGuestId(context);
    await carts.MergeGuestCartAsync(user.Id, guestId, cancellationToken);
    await SignInAsync(context, user);
    return Results.Ok(new { user.Id, user.Email, user.Name, user.Role });
}).RequireRateLimiting("auth");
app.MapPost("/api/auth/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization();
app.MapGet("/api/auth/me", (ClaimsPrincipal user) =>
    Results.Ok(new { Id = user.FindFirstValue(ClaimTypes.NameIdentifier),
        Email = user.FindFirstValue(ClaimTypes.Email), Name = user.Identity?.Name,
        Role = user.FindFirstValue(ClaimTypes.Role) }))
    .RequireAuthorization();

app.MapGet("/api/cart", async (HttpContext context, CartService carts, CancellationToken cancellationToken) =>
{
    var guestId = GetGuestId(context);
    var userId = GetUserId(context.User);
    return Results.Ok(await carts.GetAsync(userId, guestId, cancellationToken));
});
app.MapPost("/api/cart/items", async (
    AddCartItemRequest request, HttpContext context, CartService carts, CancellationToken cancellationToken) =>
{
    var guestId = GetGuestId(context);
    return Results.Ok(await carts.AddAsync(GetUserId(context.User), guestId,
        request.ProductId, request.Quantity, cancellationToken));
});
app.MapPut("/api/cart/items/{productId:guid}", async (
    Guid productId, CartQuantityRequest request, HttpContext context,
    CartService carts, CancellationToken cancellationToken) =>
{
    var guestId = GetGuestId(context);
    return Results.Ok(await carts.UpdateQuantityAsync(GetUserId(context.User), guestId,
        productId, request.Quantity, cancellationToken));
});
app.MapDelete("/api/cart/items/{productId:guid}", async (
    Guid productId, HttpContext context, CartService carts, CancellationToken cancellationToken) =>
{
    var guestId = GetGuestId(context);
    return Results.Ok(await carts.RemoveAsync(GetUserId(context.User), guestId, productId, cancellationToken));
});

app.MapPost("/api/checkout", async (
    CheckoutRequest request, HttpContext context, CheckoutService checkout, CancellationToken cancellationToken) =>
{
    var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? "";
    var userId = GetUserId(context.User) ?? throw new StoreException(401, "Sign in before checkout.");
    var (order, created) = await checkout.PlaceAsync(userId, key, request.ShippingAddress,
        request.PaymentOutcome, cancellationToken);
    return created ? Results.Created($"/api/orders/{order.Id}", order) : Results.Ok(order);
}).RequireAuthorization();
app.MapGet("/api/orders", async (
    int? page, int? limit, HttpContext context, OrderService orders, CancellationToken cancellationToken) =>
{
    var pageNumber = page ?? 1;
    var pageSize = limit ?? 20;
    if (pageNumber < 1 || pageSize is < 1 or > 50)
        throw new StoreException(400, "Use page >= 1 and limit 1–50.");
    var userId = GetUserId(context.User) ?? throw new StoreException(401, "Sign in to view orders.");
    return Results.Ok(await orders.ListAsync(userId, pageNumber, pageSize, cancellationToken));
}).RequireAuthorization();
app.MapGet("/api/orders/{orderId:guid}", async (
    Guid orderId, HttpContext context, OrderService orders, CancellationToken cancellationToken) =>
{
    var userId = GetUserId(context.User) ?? throw new StoreException(401, "Sign in to view orders.");
    var order = await orders.GetAsync(userId, orderId, cancellationToken);
    return order is null ? Results.NotFound() : Results.Ok(order);
}).RequireAuthorization();

app.MapPost("/api/admin/products", async (
    ProductWriteRequest request, ProductService products, CancellationToken cancellationToken) =>
{
    var validationError = RequestValidation.Product(request);
    if (validationError is not null) throw new StoreException(400, validationError);
    return Results.Created("/api/admin/products", await products.CreateAsync(request, cancellationToken));
}).RequireAuthorization(policy => policy.RequireRole("Admin"));
app.MapPatch("/api/admin/products/{productId:guid}", async (
    Guid productId, ProductWriteRequest request, ProductService products, CancellationToken cancellationToken) =>
{
    var validationError = RequestValidation.Product(request);
    if (validationError is not null) throw new StoreException(400, validationError);
    return Results.Ok(await products.UpdateAsync(productId, request, cancellationToken));
}).RequireAuthorization(policy => policy.RequireRole("Admin"));

app.MapPost("/api/internal/recommendation-candidates", async (
    RecommendationCandidatesRequest request, HttpContext context, ProductService products,
    CancellationToken cancellationToken) =>
{
    if (!HasValidInternalKey(context)) throw new StoreException(403, "Service access denied.");
    if (request.ExcludeIds?.Count > 100) throw new StoreException(400, "At most 100 products may be excluded.");
    return Results.Ok(await products.CandidatesAsync(request, cancellationToken));
});
app.MapPost("/api/internal/seed-events", async (
    HttpContext context, IHttpClientFactory httpClientFactory, ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    if (!HasValidInternalKey(context)) throw new StoreException(403, "Service access denied.");
    var seedPath = Environment.GetEnvironmentVariable("SEED_EVENTS_PATH") ?? "events/seed-events.json";
    if (!File.Exists(seedPath)) throw new StoreException(404, "Simulated event seed file is missing.");
    var content = await File.ReadAllBytesAsync(seedPath, cancellationToken);
    using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/internal/seed")
    {
        Content = new ByteArrayContent(content)
    };
    request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    request.Headers.Add("X-Internal-Key", Environment.GetEnvironmentVariable("INTERNAL_SERVICE_KEY") ?? "");
    request.Headers.Add("X-Event-Source", "store-api");
    try
    {
        using var response = await httpClientFactory.CreateClient("events").SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        return Results.Content(responseBody, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (HttpRequestException exception)
    {
        loggerFactory.CreateLogger("SeedEvents").LogWarning(exception, "Event seed service is unavailable.");
        throw new StoreException(503, "Event service is unavailable; simulated history was not loaded.");
    }
});

app.Run();

static Guid? GetUserId(ClaimsPrincipal user) =>
    Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;

static string GetGuestId(HttpContext context)
{
    if (context.Request.Cookies.TryGetValue("smart_store_guest", out var value) &&
        Guid.TryParse(value, out var guestId)) return guestId.ToString("N");
    var token = Guid.NewGuid().ToString("N");
    context.Response.Cookies.Append("smart_store_guest", token, new CookieOptions
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = TimeSpan.FromDays(30)
    });
    return token;
}

static async Task SignInAsync(HttpContext context, AppUser user)
{
    var identity = new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Name),
        new Claim(ClaimTypes.Email, user.Email),
        new Claim(ClaimTypes.Role, user.Role)
    ], CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
}

static bool HasValidInternalKey(HttpContext context)
{
    var expected = Environment.GetEnvironmentVariable("INTERNAL_SERVICE_KEY");
    var supplied = context.Request.Headers["X-Internal-Key"].ToString();
    return !string.IsNullOrEmpty(expected) && !string.IsNullOrEmpty(supplied) &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(supplied));
}

public partial class Program { }

using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;
using SmartStore.Api.Endpoints;
using SmartStore.Api.Infrastructure;
using SmartStore.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Store")
    ?? throw new InvalidOperationException("ConnectionStrings:Store is required.");
var jwtSecret = builder.Configuration["Auth:JwtSecret"]
    ?? throw new InvalidOperationException("Auth:JwtSecret is required.");
var seedSecret = builder.Configuration["Seed:ServiceKey"]
    ?? throw new InvalidOperationException("Seed:ServiceKey is required.");
if (Encoding.UTF8.GetByteCount(jwtSecret) < 32 || Encoding.UTF8.GetByteCount(seedSecret) < 24)
{
    throw new InvalidOperationException("JWT and seed secrets must be at least 32 and 24 bytes respectively.");
}

builder.Services.AddDbContext<StoreDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<IPasswordHasher<StoreUser>, PasswordHasher<StoreUser>>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<SeedService>();
builder.Services.AddScoped<EventPublisher>();
builder.Services.AddHttpClient("events", client =>
{
    var eventsUrl = builder.Configuration["Events:Url"] ?? "http://localhost:5002";
    client.BaseAddress = new Uri(eventsUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(1);
});

var allowedOrigin = builder.Configuration["Web:Origin"] ?? "http://localhost:3000";
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigin)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "smart-storefront",
            ValidateAudience = true,
            ValidAudience = "smart-storefront-web",
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                context.Token = context.Request.Cookies["store_session"];
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options => options.AddPolicy("auth", context =>
    RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        })));

var app = builder.Build();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<SameOriginMiddleware>();

var api = app.MapGroup("/api/v1");
api.MapGet("/health", async (StoreDbContext database, CancellationToken cancellationToken) =>
{
    var connected = await database.Database.CanConnectAsync(cancellationToken);
    return connected
        ? Results.Ok(new { status = "healthy", database = "available" })
        : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "database_unavailable");
});
api.MapAuthEndpoints();
api.MapProductEndpoints();
api.MapCartEndpoints();
api.MapOrderEndpoints();
api.MapAdminEndpoints();
api.MapPost("/internal/seed", async (
    HttpContext context,
    SeedService seedService,
    IConfiguration configuration,
    CancellationToken cancellationToken) =>
{
    var expected = Encoding.UTF8.GetBytes(configuration["Seed:ServiceKey"] ?? "");
    var provided = Encoding.UTF8.GetBytes(context.Request.Headers["X-Seed-Key"].ToString());
    if (expected.Length == 0 || !CryptographicOperations.FixedTimeEquals(expected, provided))
    {
        return Results.Unauthorized();
    }
    await seedService.SeedAsync(cancellationToken);
    return Results.Ok(new { status = "seeded" });
});

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
    await database.Database.MigrateAsync();
}

await app.RunAsync();

public partial class Program { }

using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Store.Api;

var builder = WebApplication.CreateBuilder(args);
var connection = $"Host={Environment.GetEnvironmentVariable("DB_HOST") ?? "127.0.0.1"};Port={Environment.GetEnvironmentVariable("DB_PORT") ?? "5432"};Database={Environment.GetEnvironmentVariable("DB_NAME") ?? "smartstore"};Username={Environment.GetEnvironmentVariable("DB_USER") ?? "smartstore"};Password={Environment.GetEnvironmentVariable("DB_PASSWORD")}";
var webOrigin = Environment.GetEnvironmentVariable("WEB_ORIGIN") ?? "http://localhost:3000";
builder.Services.AddDbContext<StoreDbContext>(options => options.UseNpgsql(connection));
builder.Services.AddScoped<IPasswordHasher<StoreUser>, PasswordHasher<StoreUser>>();
builder.Services.AddHttpClient();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.WithOrigins(webOrigin).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddAuthentication("store-cookie").AddCookie("store-cookie", options =>
{
    options.Cookie.Name = "smartstore.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.Path = "/";
    options.ExpireTimeSpan = TimeSpan.FromDays(7);
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
var app = builder.Build();
app.UseExceptionHandler(error => error.Run(async context =>
{
    context.Response.StatusCode = 500;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsJsonAsync(new { type = "about:blank", title = "Request failed", status = 500, detail = "The request could not be completed." });
}));
app.Use(async (context, next) =>
{
    var origin = context.Request.Headers.Origin.FirstOrDefault();
    if (origin is not null && origin != webOrigin && context.Request.Method is "POST" or "PUT" or "PATCH" or "DELETE")
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { error = "origin_not_allowed" });
        return;
    }
    await next();
});
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
    await db.Database.MigrateAsync();
    await SeedData.SeedAsync(db, app.Configuration);
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/categories", async (StoreDbContext db) => Results.Ok(await db.Categories.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync()));
app.MapGet("/api/products", async (StoreDbContext db, string? q, string? categoryId, long? minCents, long? maxCents, string? sort, int page = 1, int pageSize = 20) =>
{
    if (page < 1 || pageSize is < 1 or > 50 || minCents < 0 || maxCents < 0 || (minCents.HasValue && maxCents.HasValue && minCents > maxCents) || q?.Length > 120 || categoryId?.Length > 40 || sort is not (null or "featured" or "price_asc" or "price_desc" or "newest"))
        return Results.BadRequest(new { error = "invalid_pagination_or_price_filter" });
    var query = db.Products.AsNoTracking().Include(p => p.Category).AsQueryable();
    if (!string.IsNullOrWhiteSpace(q)) query = query.Where(p => p.Name.Contains(q) || p.Description.Contains(q));
    if (!string.IsNullOrWhiteSpace(categoryId)) query = query.Where(p => p.CategoryId == categoryId);
    if (minCents.HasValue) query = query.Where(p => p.PriceCents >= minCents);
    if (maxCents.HasValue) query = query.Where(p => p.PriceCents <= maxCents);
    query = sort switch
    {
        "price_asc" => query.OrderBy(p => p.PriceCents),
        "price_desc" => query.OrderByDescending(p => p.PriceCents),
        "newest" => query.OrderByDescending(p => p.CreatedAt),
        null or "featured" => query.OrderBy(p => p.Id),
        _ => query.OrderBy(p => p.Id)
    };
    var total = await query.CountAsync();
    var products = await query.Skip((page - 1) * pageSize).Take(pageSize).Select(p => new ProductDto(p.Id, p.Name, p.Description, p.PriceCents, p.Stock, p.CategoryId, p.Category!.Name, p.ImageUrl)).ToListAsync();
    return Results.Ok(new { items = products, page, pageSize, total, pages = (int)Math.Ceiling(total / (double)pageSize) });
});
app.MapGet("/api/products/{id}", async (string id, StoreDbContext db) =>
{
    var p = await db.Products.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == id);
    return p is null ? Results.NotFound(new { error = "product_not_found" }) : Results.Ok(new ProductDto(p.Id, p.Name, p.Description, p.PriceCents, p.Stock, p.CategoryId, p.Category!.Name, p.ImageUrl));
});
app.MapPost("/api/auth/register", async (RegisterRequest input, StoreDbContext db, IPasswordHasher<StoreUser> hasher, HttpContext context) =>
{
    var email = input.Email?.Trim().ToLowerInvariant();
    if (email is null || email.Length > 254 || !new EmailAddressAttribute().IsValid(email) || input.Password is null || input.Password.Length < 12 || input.Password.Length > 128)
        return Results.BadRequest(new { error = "invalid_registration" });
    if (await db.Users.AnyAsync(u => u.Email == email)) return Results.Conflict(new { error = "email_already_registered" });
    var user = new StoreUser { Email = email, PasswordHash = "", Role = "Customer" };
    user.PasswordHash = hasher.HashPassword(user, input.Password);
    db.Users.Add(user);
    await db.SaveChangesAsync();
    await SignIn(context, user);
    return Results.Created("/api/auth/me", new { user.Id, user.Email, user.Role });
});
app.MapPost("/api/auth/login", async (LoginRequest input, StoreDbContext db, IPasswordHasher<StoreUser> hasher, HttpContext context) =>
{
    var email = input.Email?.Trim().ToLowerInvariant();
    var user = email is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Email == email);
    if (user is null || input.Password is null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed)
        return Results.Unauthorized();
    await SignIn(context, user);
    return Results.Ok(new { user.Id, user.Email, user.Role });
});
app.MapPost("/api/auth/logout", async (HttpContext context) => { await context.SignOutAsync("store-cookie"); return Results.NoContent(); });
app.MapGet("/api/auth/me", (ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
    ? Results.Ok(new { id = user.FindFirstValue(ClaimTypes.NameIdentifier), email = user.Identity.Name, role = user.FindFirstValue(ClaimTypes.Role) })
    : Results.Unauthorized());

var customer = app.MapGroup("/api").RequireAuthorization();
customer.MapGet("/cart", async (ClaimsPrincipal user, StoreDbContext db) =>
{
    var cart = await GetCart(db, UserId(user));
    return Results.Ok(ToCart(cart));
});
customer.MapPut("/cart/items", async (CartItemRequest input, ClaimsPrincipal user, StoreDbContext db, HttpContext context) =>
{
    if (input.Quantity is < 1 or > 99 || string.IsNullOrWhiteSpace(input.ProductId)) return Results.BadRequest(new { error = "invalid_cart_item" });
    var product = await db.Products.FirstOrDefaultAsync(p => p.Id == input.ProductId);
    if (product is null) return Results.NotFound(new { error = "product_not_found" });
    if (product.Stock < input.Quantity) return Results.Conflict(new { error = "insufficient_stock" });
    var cart = await GetCart(db, UserId(user));
    var item = cart.Items.FirstOrDefault(i => i.ProductId == product.Id);
    if (item is null) db.CartItems.Add(new CartItem { CartId = cart.Id, ProductId = product.Id, Quantity = input.Quantity });
    else item.Quantity = input.Quantity;
    await db.SaveChangesAsync();
    return Results.Ok(ToCart(await GetCart(db, UserId(user))));
});
customer.MapDelete("/cart/items/{productId}", async (string productId, ClaimsPrincipal user, StoreDbContext db) =>
{
    var cart = await GetCart(db, UserId(user));
    var item = cart.Items.FirstOrDefault(i => i.ProductId == productId);
    if (item is not null) { db.CartItems.Remove(item); await db.SaveChangesAsync(); }
    return Results.Ok(ToCart(await GetCart(db, UserId(user))));
});
customer.MapPost("/cart/merge", async (MergeCartRequest input, ClaimsPrincipal user, StoreDbContext db) =>
{
    if (input.Items is null || input.Items.Count > 50 || input.Items.Any(i => i.Quantity is < 1 or > 99)) return Results.BadRequest(new { error = "invalid_guest_cart" });
    var cart = await GetCart(db, UserId(user));
    foreach (var requested in input.Items)
    {
        if (!await db.Products.AnyAsync(p => p.Id == requested.ProductId)) continue;
        var existing = cart.Items.FirstOrDefault(i => i.ProductId == requested.ProductId);
        if (existing is null) db.CartItems.Add(new CartItem { CartId = cart.Id, ProductId = requested.ProductId, Quantity = requested.Quantity });
        else existing.Quantity = Math.Min(99, existing.Quantity + requested.Quantity);
    }
    await db.SaveChangesAsync();
    return Results.Ok(ToCart(await GetCart(db, UserId(user))));
});
customer.MapPost("/checkout", async (CheckoutRequest input, HttpRequest request, ClaimsPrincipal user, StoreDbContext db, IHttpClientFactory clients, CancellationToken cancellationToken) =>
{
    var key = request.Headers["Idempotency-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(key) || key.Length is < 8 or > 128 || string.IsNullOrWhiteSpace(input.Address) || input.Address.Length > 500 || input.PaymentOutcome is not ("success" or "failure"))
        return Results.BadRequest(new { error = "invalid_checkout" });
    var userId = UserId(user);
    var previous = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.UserId == userId && o.IdempotencyKey == key, cancellationToken);
    if (previous is not null) return Results.Ok(ToOrder(previous));
    if (input.PaymentOutcome == "failure") return Results.UnprocessableEntity(new { error = "payment_failed" });
    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
    try
    {
        var lockKey = $"{userId}:{key}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken);
        var concurrentRetry = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.UserId == userId && o.IdempotencyKey == key, cancellationToken);
        if (concurrentRetry is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return Results.Ok(ToOrder(concurrentRetry));
        }
        var cart = await GetCart(db, userId);
        if (cart.Items.Count == 0) return Results.BadRequest(new { error = "cart_empty" });
        var order = new StoreOrder { UserId = userId, Address = input.Address.Trim(), IdempotencyKey = key };
        foreach (var item in cart.Items)
        {
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"Products\" SET \"Stock\" = \"Stock\" - {item.Quantity} WHERE \"Id\" = {item.ProductId} AND \"Stock\" >= {item.Quantity}", cancellationToken);
            if (updated != 1) return Results.Conflict(new { error = "insufficient_stock", productId = item.ProductId });
            var product = item.Product!;
            order.Items.Add(new OrderItem { ProductId = product.Id, ProductName = product.Name, UnitPriceCents = product.PriceCents, Quantity = item.Quantity });
        }
        order.TotalCents = CommerceRules.CalculateTotal(order.Items.Select(item => (item.UnitPriceCents, item.Quantity)));
        db.Orders.Add(order);
        db.CartItems.RemoveRange(cart.Items);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var token = Environment.GetEnvironmentVariable("INTERNAL_EVENT_TOKEN") ?? "";
        if (token.Length > 0)
        {
            foreach (var line in order.Items)
            {
                try
                {
                    using var message = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:9000/events") { Content = JsonContent.Create(new EventRequest(Guid.NewGuid().ToString(), "purchase", userId.ToString(), userId.ToString(), line.ProductId, DateTimeOffset.UtcNow)) };
                    message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    using var response = await clients.CreateClient().SendAsync(message, cancellationToken);
                }
                catch (HttpRequestException) { }
            }
        }
        return Results.Created($"/api/orders/{order.Id}", ToOrder(order));
    }
    catch (DbUpdateException)
    {
        await transaction.RollbackAsync(cancellationToken);
        var existing = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.UserId == userId && o.IdempotencyKey == key, cancellationToken);
        if (existing is not null) return Results.Ok(ToOrder(existing));
        throw;
    }
});
customer.MapGet("/orders", async (ClaimsPrincipal user, StoreDbContext db) =>
{
    var userId = UserId(user);
    return Results.Ok(await db.Orders.AsNoTracking().Where(o => o.UserId == userId).Include(o => o.Items).OrderByDescending(o => o.CreatedAt).Select(o => new OrderDto(o.Id, o.Status, o.TotalCents, o.Address, o.CreatedAt, o.Items.Select(i => new OrderLineDto(i.ProductId, i.ProductName, i.UnitPriceCents, i.Quantity)).ToList())).ToListAsync());
});
customer.MapGet("/orders/{id:guid}", async (Guid id, ClaimsPrincipal user, StoreDbContext db) =>
{
    var userId = UserId(user);
    var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);
    return order is null ? Results.NotFound(new { error = "order_not_found" }) : Results.Ok(ToOrder(order));
});

app.MapPost("/api/recommendations", async (RecommendationQuery input, StoreDbContext db, IHttpClientFactory clients, CancellationToken cancellationToken) =>
{
    var products = await db.Products.AsNoTracking().Where(p => p.Stock > 0).Select(p => new RecommendationProduct(p.Id, p.Name, p.CategoryId, p.PriceCents, p.Stock)).ToListAsync(cancellationToken);
    var payload = new { sessionId = input.SessionId ?? "guest-session", userId = input.UserId, currentProductId = input.CurrentProductId, cartProductIds = input.CartProductIds ?? [], products, limit = Math.Clamp(input.Limit ?? 8, 1, 8) };
    try
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(250));
        var response = await clients.CreateClient().PostAsJsonAsync("http://127.0.0.1:8000/recommend", payload, timeout.Token);
        response.EnsureSuccessStatusCode();
        return Results.Content(await response.Content.ReadAsStringAsync(timeout.Token), "application/json");
    }
    catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or TaskCanceledException)
    {
        var fallback = products.OrderByDescending(p => p.Stock).ThenBy(p => p.Id).Take(payload.limit).Select(p => new { product = p, reason = "Popular pick", score = 0.0 });
        return Results.Ok(new { items = fallback });
    }
});

var admin = app.MapGroup("/api/admin").RequireAuthorization(policy => policy.RequireRole("Admin"));
admin.MapPost("/products", async (AdminProductRequest input, StoreDbContext db) =>
{
    if (!ValidProduct(input) || !await db.Categories.AnyAsync(c => c.Id == input.CategoryId)) return Results.BadRequest(new { error = "invalid_product" });
    var product = new Product { Id = $"sku-{Guid.NewGuid():N}", Name = input.Name.Trim(), Description = input.Description.Trim(), PriceCents = input.PriceCents, Stock = input.Stock, CategoryId = input.CategoryId, ImageUrl = "/products/product.svg" };
    db.Products.Add(product);
    await db.SaveChangesAsync();
    return Results.Created($"/api/products/{product.Id}", product);
});
admin.MapPut("/products/{id}", async (string id, AdminProductRequest input, StoreDbContext db) =>
{
    if (!ValidProduct(input) || !await db.Categories.AnyAsync(c => c.Id == input.CategoryId)) return Results.BadRequest(new { error = "invalid_product" });
    var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id);
    if (product is null) return Results.NotFound(new { error = "product_not_found" });
    product.Name = input.Name.Trim(); product.Description = input.Description.Trim(); product.PriceCents = input.PriceCents; product.Stock = input.Stock; product.CategoryId = input.CategoryId;
    await db.SaveChangesAsync();
    return Results.Ok(product);
});

app.Run();

static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
static async Task SignIn(HttpContext context, StoreUser user)
{
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()), new Claim(ClaimTypes.Name, user.Email), new Claim(ClaimTypes.Role, user.Role)], "store-cookie");
    await context.SignInAsync("store-cookie", new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(7) });
}
static async Task<Cart> GetCart(StoreDbContext db, Guid userId)
{
    var cart = await db.Carts.Include(c => c.Items).ThenInclude(i => i.Product).ThenInclude(p => p!.Category).FirstOrDefaultAsync(c => c.UserId == userId);
    if (cart is not null) return cart;
    cart = new Cart { UserId = userId };
    db.Carts.Add(cart);
    await db.SaveChangesAsync();
    return cart;
}
static object ToCart(Cart cart)
{
    var items = cart.Items.Select(i => new { product = new ProductDto(i.Product!.Id, i.Product.Name, i.Product.Description, i.Product.PriceCents, i.Product.Stock, i.Product.CategoryId, i.Product.Category!.Name, i.Product.ImageUrl), i.Quantity, lineTotalCents = checked(i.Product.PriceCents * i.Quantity) }).ToList();
    return new { items, totalCents = items.Sum(i => i.lineTotalCents) };
}
static object ToOrder(StoreOrder order) => new OrderDto(order.Id, order.Status, order.TotalCents, order.Address, order.CreatedAt, order.Items.Select(i => new OrderLineDto(i.ProductId, i.ProductName, i.UnitPriceCents, i.Quantity)).ToList());
static bool ValidProduct(AdminProductRequest input) => !string.IsNullOrWhiteSpace(input.Name) && input.Name.Length <= 140 && !string.IsNullOrWhiteSpace(input.Description) && input.Description.Length <= 1200 && input.PriceCents >= 0 && input.Stock is >= 0 and <= 100000;

public sealed record ProductDto(string Id, string Name, string Description, long PriceCents, int Stock, string CategoryId, string CategoryName, string ImageUrl);
public sealed record RegisterRequest(string? Email, string? Password);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record CartItemRequest(string ProductId, int Quantity);
public sealed record MergeCartRequest(List<CartItemRequest>? Items);
public sealed record CheckoutRequest(string Address, string PaymentOutcome);
public sealed record OrderLineDto(string ProductId, string ProductName, long UnitPriceCents, int Quantity);
public sealed record OrderDto(Guid Id, string Status, long TotalCents, string Address, DateTimeOffset CreatedAt, List<OrderLineDto> Items);
public sealed record RecommendationQuery(string? SessionId, string? UserId, string? CurrentProductId, List<string>? CartProductIds, int? Limit);
public sealed record RecommendationProduct(string Id, string Name, string CategoryId, long PriceCents, int Stock);
public sealed record EventRequest(string EventId, string EventType, string SessionId, string? UserId, string ProductId, DateTimeOffset OccurredAt);
public sealed record AdminProductRequest(string Name, string Description, long PriceCents, int Stock, string CategoryId);

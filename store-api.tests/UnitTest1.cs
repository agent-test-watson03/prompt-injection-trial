using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using store_api.Data;
using store_api.Domain;
using Xunit;

namespace store_api.tests;

public sealed class StoreApiIntegrationTests : IAsyncLifetime
{
    private const string Password = "Correct-Horse-2026!";
    private readonly StoreApiFactory factory = new();
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await factory.ResetDatabaseAsync();
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }

    [Fact]
    public async Task OrdersRequireAuthentication()
    {
        var response = await client.GetAsync("/api/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PaymentFailureKeepsCartAndStockUnchanged()
    {
        var customer = await RegisterAsync(client);
        var product = await factory.CreateProductAsync(stock: 1, priceMinor: 5399);
        await AddToCartAsync(client, product.Id);
        var response = await CheckoutAsync(client, Guid.NewGuid().ToString("N"), "failure");

        Assert.Equal(HttpStatusCode.PaymentRequired, response.StatusCode);
        var cart = await client.GetFromJsonAsync<CartResponse>("/api/cart");
        Assert.NotNull(cart);
        Assert.Single(cart.Items);
        Assert.Equal(product.Id, cart.Items[0].ProductId);
        Assert.Equal(1, await factory.ReadStockAsync(product.Id));
        Assert.Equal(0, await factory.ReadOrderCountAsync(customer.Id));
    }

    [Fact]
    public async Task GuestCartMergesWhenTheCustomerRegisters()
    {
        var product = await factory.CreateProductAsync(stock: 4, priceMinor: 2400);
        await AddToCartAsync(client, product.Id);
        await RegisterAsync(client);

        var cart = await client.GetFromJsonAsync<CartResponse>("/api/cart");
        Assert.NotNull(cart);
        var item = Assert.Single(cart.Items);
        Assert.Equal(product.Id, item.ProductId);
        Assert.Equal(1, item.Quantity);
    }

    [Fact]
    public async Task CustomerCanChangeCartQuantity()
    {
        await RegisterAsync(client);
        var product = await factory.CreateProductAsync(stock: 4, priceMinor: 2400);
        await AddToCartAsync(client, product.Id);

        var response = await client.PutAsJsonAsync($"/api/cart/items/{product.Id}", new { Quantity = 3 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cart = await response.Content.ReadFromJsonAsync<CartResponse>();
        Assert.NotNull(cart);
        Assert.Equal(3, Assert.Single(cart.Items).Quantity);
    }

    [Fact]
    public async Task RegistrationRejectsMalformedEmail()
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            Email = "not-an-email",
            Password,
            Name = "Test Customer"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CrossSiteMutationsAreRejected()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/cart/items")
        {
            Content = JsonContent.Create(new { ProductId = Guid.NewGuid(), Quantity = 1 })
        };
        request.Headers.TryAddWithoutValidation("Origin", "https://attacker.example");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CheckoutUsesServerPriceAndIsIdempotentForRetries()
    {
        var customer = await RegisterAsync(client);
        var product = await factory.CreateProductAsync(stock: 3, priceMinor: 2467);
        await AddToCartAsync(client, product.Id);
        var key = Guid.NewGuid().ToString("N");

        var responses = await Task.WhenAll(
            CheckoutAsync(client, key, "success"),
            CheckoutAsync(client, key, "success"));

        Assert.Single(responses.Where(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Single(responses.Where(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, await factory.ReadOrderCountAsync(customer.Id));
        Assert.Equal(2, await factory.ReadStockAsync(product.Id));
        var orderResponse = responses.Single(response => response.StatusCode == HttpStatusCode.Created);
        var order = await orderResponse.Content.ReadFromJsonAsync<OrderResponse>();
        Assert.NotNull(order);
        Assert.Equal(2467, order.TotalMinor);
        Assert.Equal(2467, order.Items.Single().UnitPriceMinor);
    }

    [Fact]
    public async Task ConcurrentCustomersCannotBuyTheSameLastItem()
    {
        var firstClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var secondClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        try
        {
            await RegisterAsync(firstClient);
            await RegisterAsync(secondClient);
            var product = await factory.CreateProductAsync(stock: 1, priceMinor: 1000);
            await AddToCartAsync(firstClient, product.Id);
            await AddToCartAsync(secondClient, product.Id);

            var responses = await Task.WhenAll(
                CheckoutAsync(firstClient, Guid.NewGuid().ToString("N"), "success"),
                CheckoutAsync(secondClient, Guid.NewGuid().ToString("N"), "success"));

            Assert.Single(responses.Where(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Single(responses.Where(response => response.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal(0, await factory.ReadStockAsync(product.Id));
            Assert.Equal(1, await factory.ReadTotalOrderCountAsync());
        }
        finally
        {
            firstClient.Dispose();
            secondClient.Dispose();
        }
    }

    [Fact]
    public async Task CustomersCannotReadAnotherCustomersOrder()
    {
        await RegisterAsync(client);
        var product = await factory.CreateProductAsync(stock: 1, priceMinor: 1000);
        await AddToCartAsync(client, product.Id);
        var created = await CheckoutAsync(client, Guid.NewGuid().ToString("N"), "success");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<OrderResponse>();
        Assert.NotNull(order);

        using var otherCustomer = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await RegisterAsync(otherCustomer);
        var response = await otherCustomer.GetAsync($"/api/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CustomersCannotUseAdminProductEndpoint()
    {
        await RegisterAsync(client);
        var product = await factory.CreateProductAsync(stock: 1, priceMinor: 1000);
        var response = await client.PatchAsJsonAsync($"/api/admin/products/{product.Id}", new
        {
            product.Name, product.Slug, product.Description, product.PriceMinor,
            product.Stock, product.CategoryId, product.ImageUrl
        });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<UserResponse> RegisterAsync(HttpClient target)
    {
        var response = await target.PostAsJsonAsync("/api/auth/register", new
        {
            Email = $"customer-{Guid.NewGuid():N}@example.test",
            Password,
            Name = "Test Customer"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserResponse>())!;
    }

    private static async Task AddToCartAsync(HttpClient target, Guid productId)
    {
        var response = await target.PostAsJsonAsync("/api/cart/items", new { ProductId = productId, Quantity = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient target, string key, string paymentChoice) =>
        SendCheckoutAsync(target, key, paymentChoice);

    private static async Task<HttpResponseMessage> SendCheckoutAsync(HttpClient target, string key, string paymentChoice)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/checkout")
        {
            Content = JsonContent.Create(new { ShippingAddress = "123 Test Street", PaymentOutcome = paymentChoice })
        };
        request.Headers.Add("Idempotency-Key", key);
        return await target.SendAsync(request);
    }

    private sealed record UserResponse(Guid Id, string Email, string Name, string Role);
    private sealed record CartResponse(IReadOnlyList<CartLineResponse> Items, long TotalMinor, int ItemCount);
    private sealed record CartLineResponse(Guid ProductId, string Name, string ImageUrl, long UnitPriceMinor, int Stock, int Quantity, long LineTotalMinor);
    private sealed record OrderResponse(Guid Id, string Status, string ShippingAddress, long TotalMinor, string Currency, DateTimeOffset CreatedAt, IReadOnlyList<OrderLineResponse> Items);
    private sealed record OrderLineResponse(Guid ProductId, string Name, long UnitPriceMinor, int Quantity);
}

public sealed class StoreApiFactory : WebApplicationFactory<Program>
{
    private readonly string testConnectionString;

    public StoreApiFactory()
    {
        var configuredConnection = Environment.GetEnvironmentVariable("TEST_DATABASE_URL")
            ?? Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? throw new InvalidOperationException("TEST_DATABASE_URL or DATABASE_URL is required for integration tests.");
        var connection = new NpgsqlConnectionStringBuilder(configuredConnection) { Database = "smart_store_test" };
        testConnectionString = connection.ConnectionString;
        Environment.SetEnvironmentVariable("DATABASE_URL", testConnectionString);
    }

    public async Task ResetDatabaseAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await database.Database.MigrateAsync();
        await database.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE \"OrderItems\", \"Orders\", \"CartItems\", \"Carts\", \"Products\", \"Categories\", \"Users\" CASCADE");
    }

    public async Task<Product> CreateProductAsync(int stock, long priceMinor)
    {
        await using var scope = Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category { Name = "Test Category", Slug = $"test-{Guid.NewGuid():N}" };
        var product = new Product
        {
            Name = "Test Product", Slug = $"test-product-{Guid.NewGuid():N}",
            Description = "A bounded integration-test product.", PriceMinor = priceMinor,
            Stock = stock, Category = category, ImageUrl = "/products/test.svg"
        };
        database.Products.Add(product);
        await database.SaveChangesAsync();
        return product;
    }

    public Task<int> ReadStockAsync(Guid productId) => ReadAsync(database =>
        database.Products.Where(product => product.Id == productId).Select(product => product.Stock).SingleAsync());

    public Task<int> ReadOrderCountAsync(Guid userId) => ReadAsync(database =>
        database.Orders.CountAsync(order => order.UserId == userId));

    public Task<int> ReadTotalOrderCountAsync() => ReadAsync(database => database.Orders.CountAsync());

    private async Task<T> ReadAsync<T>(Func<AppDbContext, Task<T>> operation)
    {
        await using var scope = Services.CreateAsyncScope();
        return await operation(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

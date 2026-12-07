using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartStore.Api.Data;
using SmartStore.Api.Models;
using SmartStore.Api.Services;
using Xunit;

namespace SmartStore.Api.Tests;

[Collection("postgres")]
public sealed class OrderServiceTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Failed_payment_keeps_cart_and_stock_unchanged()
    {
        var scenario = await CreateScenarioAsync(fixture);
        await using var database = CreateContext(scenario.ConnectionString);
        var service = CreateService(database);

        var result = await service.CheckoutAsync(scenario.User, "failed-payment-key-0001",
            Checkout("failure"), CancellationToken.None);

        Assert.True(result.PaymentFailed);
        Assert.Null(result.Order);
        Assert.Equal(1, await database.Products.Where(product => product.Id == scenario.ProductId)
            .Select(product => product.Stock).SingleAsync());
        Assert.Equal(1, await database.CartItems.CountAsync(item => item.CartId == scenario.CartId));
        Assert.Empty(await database.Orders.ToListAsync());
    }

    [Fact]
    public async Task Concurrent_customers_cannot_buy_the_last_unit_twice()
    {
        var scenario = await CreateScenarioAsync(fixture, secondCustomer: true);
        await using (var setup = CreateContext(scenario.ConnectionString))
        {
            var secondUser = NewUser("second@smartstore.test");
            setup.Users.Add(secondUser);
            setup.Carts.Add(new Cart
            {
                Id = Guid.NewGuid(),
                UserId = secondUser.Id,
                UpdatedAt = DateTimeOffset.UtcNow,
                Items = [new CartItem
                {
                    Id = Guid.NewGuid(),
                    ProductId = scenario.ProductId,
                    Quantity = 1
                }]
            });
            await setup.SaveChangesAsync();
            scenario = scenario with { SecondUser = secondUser };
        }

        var firstCheckout = AttemptCheckoutAsync(scenario.ConnectionString, scenario.User,
            "last-stock-customer-a-01");
        var secondCheckout = AttemptCheckoutAsync(scenario.ConnectionString, scenario.SecondUser!,
            "last-stock-customer-b-01");
        var outcomes = await Task.WhenAll(firstCheckout, secondCheckout);

        Assert.Single(outcomes.Where(outcome => outcome is not null));
        await using var verify = CreateContext(scenario.ConnectionString);
        Assert.Equal(0, await verify.Products.Where(product => product.Id == scenario.ProductId)
            .Select(product => product.Stock).SingleAsync());
        Assert.Equal(1, await verify.Orders.CountAsync());
    }

    [Fact]
    public async Task Repeated_idempotency_key_returns_the_original_order_and_price_snapshot()
    {
        var scenario = await CreateScenarioAsync(fixture);
        await using var database = CreateContext(scenario.ConnectionString);
        var service = CreateService(database);
        const string key = "repeatable-order-key-0001";

        var first = await service.CheckoutAsync(scenario.User, key, Checkout("success"), CancellationToken.None);
        await database.Products.Where(product => product.Id == scenario.ProductId)
            .ExecuteUpdateAsync(update => update.SetProperty(product => product.PriceMinor, 9999));
        var retry = await service.CheckoutAsync(scenario.User, key, Checkout("success"), CancellationToken.None);

        Assert.NotNull(first.Order);
        Assert.Equal(first.Order.Id, retry.Order!.Id);
        Assert.Equal(2500, retry.Order.Items.Single().UnitPriceMinor);
        Assert.Equal(1, await database.Orders.CountAsync());
        Assert.Equal(0, await database.Products.Where(product => product.Id == scenario.ProductId)
            .Select(product => product.Stock).SingleAsync());
    }

    [Fact]
    public async Task Customer_cannot_read_another_customers_order()
    {
        var scenario = await CreateScenarioAsync(fixture);
        await using var database = CreateContext(scenario.ConnectionString);
        var service = CreateService(database);
        var placed = await service.CheckoutAsync(scenario.User, "owned-order-key-00001",
            Checkout("success"), CancellationToken.None);
        var otherCustomerId = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<StoreException>(() =>
            service.GetAsync(otherCustomerId, placed.Order!.Id, CancellationToken.None));

        Assert.Equal(404, error.StatusCode);
        Assert.Equal("order_not_found", error.Code);
    }

    private static async Task<CheckoutResult?> AttemptCheckoutAsync(
        string connectionString,
        User user,
        string key)
    {
        await using var database = CreateContext(connectionString);
        try
        {
            return await CreateService(database).CheckoutAsync(user, key, Checkout("success"), CancellationToken.None);
        }
        catch (StoreException exception) when (exception.StatusCode == 409)
        {
            return null;
        }
    }

    private static async Task<Scenario> CreateScenarioAsync(PostgresFixture fixture, bool secondCustomer = false)
    {
        await using var database = await fixture.CreateDatabaseAsync();
        var category = new Category { Id = Guid.NewGuid(), Name = "Kitchen", Slug = Guid.NewGuid().ToString("N") };
        var user = NewUser("buyer@smartstore.test");
        var product = new Product
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Stoneware Travel Mug",
            Description = "A double-wall ceramic mug for the daily commute.",
            PriceMinor = 2500,
            Stock = 1,
            ImageUrl = "https://picsum.photos/seed/travel-mug/640/480",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var cart = new Cart
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
            Items = [new CartItem { Id = Guid.NewGuid(), ProductId = product.Id, Quantity = 1 }]
        };
        database.AddRange(category, user, product, cart);
        await database.SaveChangesAsync();
        var connectionString = database.Database.GetConnectionString()!;
        return new Scenario(connectionString, product.Id, cart.Id, user,
            secondCustomer ? NewUser("second@smartstore.test") : null);
    }

    private static StoreDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<StoreDbContext>().UseNpgsql(connectionString).Options);

    private static OrderService CreateService(StoreDbContext database)
    {
        var publisher = new PurchaseEventPublisher(
            new HttpClient(new AcceptedHandler()) { BaseAddress = new Uri("http://events") },
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Store:EventsToken"] = "test-service-token"
            }).Build(),
            NullLogger<PurchaseEventPublisher>.Instance);
        return new OrderService(database, publisher, NullLogger<OrderService>.Instance);
    }

    private static User NewUser(string email) => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        PasswordHash = "test-hash",
        Role = "Customer",
        CreatedAt = DateTimeOffset.UtcNow
    };

    private static CheckoutRequest Checkout(string outcome) => new(
        "Taylor Morgan", "18 River Road", "Unit 4", "Portland", "Oregon", "97205", outcome);

    private sealed record Scenario(
        string ConnectionString,
        Guid ProductId,
        Guid CartId,
        User User,
        User? SecondUser);

    private sealed class AcceptedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
    }
}

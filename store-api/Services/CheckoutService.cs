using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using store_api.Contracts;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class CheckoutService(
    AppDbContext database,
    IHttpClientFactory httpClientFactory,
    ILogger<CheckoutService> logger)
{
    public async Task<(OrderDto Order, bool Created)> PlaceAsync(
        Guid userId, string key, string address, string paymentChoice, CancellationToken cancellationToken)
    {
        if (key.Length is < 16 or > 128 || string.IsNullOrWhiteSpace(address) || address.Trim().Length > 500)
            throw new StoreException(400, "A valid idempotency key and shipping address are required.");
        if (paymentChoice is not ("success" or "failure"))
            throw new StoreException(400, "Choose a supported fake payment outcome.");
        var previousOrder = await FindOrderAsync(userId, key, cancellationToken);
        if (previousOrder is not null) return (ToDto(previousOrder), false);
        if (paymentChoice == "failure") throw new StoreException(402, "Fake payment was declined. Your cart and stock are unchanged.");

        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            previousOrder = await FindOrderAsync(userId, key, cancellationToken);
            if (previousOrder is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (ToDto(previousOrder), false);
            }

            var cart = await database.Carts.AsNoTracking()
                .SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken)
                ?? throw new StoreException(409, "Your cart is empty.");
            var lines = await database.CartItems.AsNoTracking()
                .Where(item => item.CartId == cart.Id)
                .OrderBy(item => item.ProductId)
                .Select(item => new { item.ProductId, item.Quantity })
                .ToListAsync(cancellationToken);
            if (lines.Count == 0) throw new StoreException(409, "Your cart is empty.");

            foreach (var line in lines)
            {
                var updated = await database.Products.Where(product => product.Id == line.ProductId &&
                        product.IsActive && product.Stock >= line.Quantity)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(
                        product => product.Stock, product => product.Stock - line.Quantity), cancellationToken);
                if (updated != 1) throw new StoreException(409, "A product is out of stock. Your cart is unchanged.");
            }

            var products = await database.Products.AsNoTracking()
                .Where(product => lines.Select(line => line.ProductId).Contains(product.Id))
                .ToDictionaryAsync(product => product.Id, cancellationToken);
            var order = new StoreOrder
            {
                UserId = userId,
                IdempotencyKey = key,
                ShippingAddress = address.Trim(),
                Status = "placed"
            };
            foreach (var line in lines)
            {
                var product = products[line.ProductId];
                order.Items.Add(new OrderItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    UnitPriceMinor = product.PriceMinor,
                    Quantity = line.Quantity
                });
                order.TotalMinor = checked(order.TotalMinor + checked(product.PriceMinor * line.Quantity));
            }
            database.Orders.Add(order);
            database.CartItems.RemoveRange(database.CartItems.Where(item => item.CartId == cart.Id));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await SendPurchaseEventsAsync(order, cancellationToken);
            return (ToDto(order), true);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        {
            await transaction.RollbackAsync(cancellationToken);
            previousOrder = await FindOrderAsync(userId, key, cancellationToken);
            if (previousOrder is not null) return (ToDto(previousOrder), false);
            throw new StoreException(409, "This checkout request conflicted with another order.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task<StoreOrder?> FindOrderAsync(Guid userId, string key, CancellationToken cancellationToken) =>
        await database.Orders.AsNoTracking().Include(order => order.Items)
            .SingleOrDefaultAsync(order => order.UserId == userId && order.IdempotencyKey == key, cancellationToken);

    private async Task SendPurchaseEventsAsync(StoreOrder order, CancellationToken cancellationToken)
    {
        var eventClient = httpClientFactory.CreateClient("events");
        var internalKey = Environment.GetEnvironmentVariable("INTERNAL_SERVICE_KEY") ?? "";
        foreach (var item in order.Items)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/events")
            {
                Content = JsonContent.Create(new
                {
                    id = Guid.NewGuid(), type = "purchase", sessionId = $"user:{order.UserId:N}",
                    userId = order.UserId, productId = item.ProductId, occurredAt = DateTimeOffset.UtcNow
                })
            };
            request.Headers.Add("X-Internal-Key", internalKey);
            request.Headers.Add("X-Event-Source", "store-api");
            try
            {
                using var response = await eventClient.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"Event intake returned {(int)response.StatusCode}.");
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning(exception, "Purchase event delivery failed for order {OrderId}.", order.Id);
            }
        }
    }

    private static OrderDto ToDto(StoreOrder order) => new(
        order.Id, order.Status, order.ShippingAddress, order.TotalMinor, "USD", order.CreatedAt,
        order.Items.Select(item => new OrderItemDto(item.ProductId, item.ProductName,
            item.UnitPriceMinor, item.Quantity)).ToList());
}

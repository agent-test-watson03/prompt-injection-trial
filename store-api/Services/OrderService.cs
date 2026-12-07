using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public sealed class OrderService(
    StoreDbContext database,
    PurchaseEventPublisher eventPublisher,
    ILogger<OrderService> logger)
{
    public async Task<CheckoutResult> CheckoutAsync(
        User user,
        string idempotencyKey,
        CheckoutRequest request,
        CancellationToken cancellationToken)
    {
        ValidateCheckout(idempotencyKey, request);
        if (request.PaymentOutcome == "failure")
        {
            return new CheckoutResult(null, true, "Payment was declined. Your cart and stock are unchanged.");
        }

        var existing = await FindOrderAsync(user.Id, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return new CheckoutResult(ToDto(existing), false, null);
        }

        var cart = await database.Carts.Include(entry => entry.Items).ThenInclude(item => item.Product)
            .SingleOrDefaultAsync(entry => entry.UserId == user.Id, cancellationToken);
        if (cart is null || cart.Items.Count == 0)
        {
            throw new StoreException(409, "empty_cart", "Add an available product before checkout.");
        }

        var order = CreateOrder(user.Id, idempotencyKey, request, cart.Items);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        foreach (var item in cart.Items)
        {
            var changed = await database.Products
                .Where(product => product.Id == item.ProductId && product.Stock >= item.Quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(
                    product => product.Stock, product => product.Stock - item.Quantity), cancellationToken);
            if (changed != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                var duplicate = await FindOrderAsync(user.Id, idempotencyKey, cancellationToken);
                if (duplicate is not null)
                {
                    return new CheckoutResult(ToDto(duplicate), false, null);
                }

                throw new StoreException(409, "stock_unavailable", "One or more items are no longer available.");
            }
        }

        database.Orders.Add(order);
        database.CartItems.RemoveRange(cart.Items);
        cart.UpdatedAt = DateTimeOffset.UtcNow;
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            var duplicate = await FindOrderAsync(user.Id, idempotencyKey, cancellationToken);
            if (duplicate is not null)
            {
                return new CheckoutResult(ToDto(duplicate), false, null);
            }

            logger.LogError(exception, "Order persistence failed for customer {UserId}", user.Id);
            throw new StoreException(409, "checkout_conflict", "Checkout could not be completed. Retry with the same key.");
        }

        await eventPublisher.PublishAsync(order, cancellationToken);
        return new CheckoutResult(ToDto(order), false, null);
    }

    public async Task<PageResult<OrderDto>> ListAsync(
        Guid userId,
        int page,
        CancellationToken cancellationToken)
    {
        ValidatePage(page);
        var query = database.Orders.AsNoTracking().Where(order => order.UserId == userId);
        var total = await query.CountAsync(cancellationToken);
        var orders = await query.Include(order => order.Items)
            .OrderByDescending(order => order.CreatedAt).ThenBy(order => order.Id)
            .Skip((page - 1) * ProductService.PageSize).Take(ProductService.PageSize)
            .ToListAsync(cancellationToken);
        return new PageResult<OrderDto>(orders.Select(ToDto).ToArray(), page, ProductService.PageSize, total);
    }

    public async Task<OrderDto> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await database.Orders.AsNoTracking().Include(entry => entry.Items)
            .SingleOrDefaultAsync(entry => entry.Id == orderId && entry.UserId == userId, cancellationToken);
        return order is null
            ? throw new StoreException(404, "order_not_found", "Order was not found.")
            : ToDto(order);
    }

    private async Task<Order?> FindOrderAsync(
        Guid userId,
        string key,
        CancellationToken cancellationToken) =>
        await database.Orders.AsNoTracking().Include(order => order.Items)
            .SingleOrDefaultAsync(order => order.UserId == userId && order.IdempotencyKey == key,
                cancellationToken);

    private static Order CreateOrder(
        Guid userId,
        string key,
        CheckoutRequest request,
        IReadOnlyCollection<CartItem> cartItems)
    {
        long total = 0;
        foreach (var item in cartItems)
        {
            total = checked(total + item.Product!.PriceMinor * item.Quantity);
        }

        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Status = "Processing",
            TotalMinor = total,
            AddressName = request.AddressName.Trim(),
            AddressLine1 = request.AddressLine1.Trim(),
            AddressLine2 = request.AddressLine2?.Trim() ?? string.Empty,
            City = request.City.Trim(),
            Region = request.Region.Trim(),
            PostalCode = request.PostalCode.Trim(),
            IdempotencyKey = key,
            CreatedAt = DateTimeOffset.UtcNow
        };
        order.Items.AddRange(cartItems.Select(item => new OrderItem
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            ProductId = item.ProductId,
            ProductName = item.Product!.Name,
            UnitPriceMinor = item.Product.PriceMinor,
            Quantity = item.Quantity
        }));
        return order;
    }

    private static OrderDto ToDto(Order order) => new(
        order.Id,
        order.Status,
        order.TotalMinor,
        order.CreatedAt,
        order.AddressName,
        order.AddressLine1,
        order.AddressLine2,
        order.City,
        order.Region,
        order.PostalCode,
        order.Items.Select(item => new OrderLineDto(
            item.ProductId, item.ProductName, item.UnitPriceMinor, item.Quantity)).ToArray());

    private static void ValidateCheckout(string key, CheckoutRequest request)
    {
        if (key.Length is < 16 or > 128 || request.PaymentOutcome is not ("success" or "failure"))
        {
            throw new StoreException(400, "invalid_checkout", "Use a valid idempotency key and payment outcome.");
        }

        if (string.IsNullOrWhiteSpace(request.AddressName) ||
            string.IsNullOrWhiteSpace(request.AddressLine1) ||
            string.IsNullOrWhiteSpace(request.City) ||
            string.IsNullOrWhiteSpace(request.Region) ||
            string.IsNullOrWhiteSpace(request.PostalCode) ||
            request.AddressName.Trim().Length is < 2 or > 120 ||
            request.AddressLine1.Trim().Length is < 3 or > 180 ||
            (request.AddressLine2?.Trim().Length ?? 0) > 180 ||
            request.City.Trim().Length is < 2 or > 100 ||
            request.Region.Trim().Length is < 2 or > 100 ||
            request.PostalCode.Trim().Length is < 3 or > 24)
        {
            throw new StoreException(400, "invalid_address", "Complete each required delivery address field.");
        }
    }

    private static void ValidatePage(int page)
    {
        if (page is < 1 or > 1000)
        {
            throw new StoreException(400, "invalid_page", "Page must be between 1 and 1000.");
        }
    }
}

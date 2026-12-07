using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;

namespace SmartStore.Api.Services;

public sealed class CheckoutService(
    StoreDbContext database,
    EventPublisher events)
{
    public async Task<OrderView> CheckoutAsync(
        HttpContext context,
        Guid userId,
        string idempotencyKey,
        CheckoutRequest request,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey.Length is < 16 or > 128)
        {
            throw new ApiException(400, "invalid_idempotency_key", "Provide a valid idempotency key.");
        }
        if (string.IsNullOrWhiteSpace(request.Address) || request.Address.Length > 300)
        {
            throw new ApiException(400, "invalid_address", "Provide a valid delivery address.");
        }

        var existing = await FindOrderAsync(userId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return ToView(existing);
        }
        if (request.PaymentResult == "failure")
        {
            throw new ApiException(402, "payment_failed", "Payment was declined. Your cart and stock are unchanged.");
        }
        if (request.PaymentResult != "success")
        {
            throw new ApiException(400, "invalid_payment_result", "Choose success or failure for the fake payment.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var cart = await database.Carts.Include(candidate => candidate.Items)
                .ThenInclude(item => item.Product)
                .FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
            if (cart is null || cart.Items.Count == 0)
            {
                throw new ApiException(400, "empty_cart", "Add an item before checkout.");
            }

            var order = new StoreOrder
            {
                UserId = userId,
                IdempotencyKey = idempotencyKey,
                Address = request.Address.Trim(),
                Status = "Confirmed"
            };
            foreach (var cartItem in cart.Items.OrderBy(item => item.ProductId))
            {
                if (cartItem.Product is null || !cartItem.Product.Active)
                {
                    throw new ApiException(409, "product_unavailable", "A cart item is no longer available.");
                }
                var changed = await database.Products
                    .Where(product => product.Id == cartItem.ProductId
                        && product.Active && product.Stock >= cartItem.Quantity)
                    .ExecuteUpdateAsync(update => update.SetProperty(
                        product => product.Stock,
                        product => product.Stock - cartItem.Quantity), cancellationToken);
                if (changed != 1)
                {
                    throw new ApiException(409, "insufficient_stock", "Stock changed. Review your cart and try again.");
                }

                order.Items.Add(new OrderItem
                {
                    ProductId = cartItem.ProductId,
                    ProductName = cartItem.Product.Name,
                    UnitPriceMinor = cartItem.Product.PriceMinor,
                    Quantity = cartItem.Quantity
                });
                order.TotalMinor = checked(order.TotalMinor + cartItem.Product.PriceMinor * cartItem.Quantity);
            }

            database.Orders.Add(order);
            database.CartItems.RemoveRange(cart.Items);
            cart.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            foreach (var orderItem in order.Items)
            {
                await events.PublishAsync(new StoreEvent(
                    Guid.NewGuid(),
                    CartSessionId(context, userId),
                    userId,
                    orderItem.ProductId,
                    "purchase",
                    DateTimeOffset.UtcNow), cancellationToken);
            }
            return ToView(order);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            var concurrentOrder = await FindOrderAsync(userId, idempotencyKey, cancellationToken);
            if (concurrentOrder is not null)
            {
                return ToView(concurrentOrder);
            }
            throw new ApiException(409, "idempotency_conflict", "The checkout key is already in use.");
        }
    }

    public async Task<IReadOnlyList<OrderView>> ListAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ValidatePagination(page, pageSize);
        var orders = await database.Orders.AsNoTracking()
            .Where(order => order.UserId == userId)
            .OrderByDescending(order => order.CreatedAt)
            .ThenBy(order => order.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(order => order.Items)
            .ToListAsync(cancellationToken);
        return orders.Select(ToView).ToList();
    }

    public async Task<OrderView> GetAsync(
        Guid userId,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var order = await database.Orders.AsNoTracking()
            .Include(candidate => candidate.Items)
            .FirstOrDefaultAsync(candidate => candidate.Id == orderId && candidate.UserId == userId,
                cancellationToken);
        return order is null
            ? throw new ApiException(404, "not_found", "Order was not found.")
            : ToView(order);
    }

    private Task<StoreOrder?> FindOrderAsync(
        Guid userId,
        string key,
        CancellationToken cancellationToken) => database.Orders.AsNoTracking()
        .Include(order => order.Items)
        .FirstOrDefaultAsync(order => order.UserId == userId && order.IdempotencyKey == key,
            cancellationToken);

    private static void ValidatePagination(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 40)
        {
            throw new ApiException(400, "invalid_pagination", "Use page >= 1 and pageSize between 1 and 40.");
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return true;
            }
            current = current.InnerException;
        }
        return false;
    }

    private static string CartSessionId(HttpContext context, Guid userId) =>
        context.Request.Cookies.TryGetValue("store_guest", out var sessionId)
            && !string.IsNullOrWhiteSpace(sessionId)
                ? sessionId
                : userId.ToString("D");

    private static OrderView ToView(StoreOrder order) => new(
        order.Id,
        order.Status,
        order.Address,
        order.TotalMinor,
        order.CreatedAt,
        order.Items.Select(item => new OrderLineView(
            item.ProductId,
            item.ProductName,
            item.UnitPriceMinor,
            item.Quantity)).ToList());
}

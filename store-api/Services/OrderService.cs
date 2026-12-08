using Microsoft.EntityFrameworkCore;
using store_api.Contracts;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class OrderService(AppDbContext database)
{
    public async Task<PageDto<OrderDto>> ListAsync(Guid userId, int page, int limit, CancellationToken cancellationToken)
    {
        var orders = database.Orders.AsNoTracking().Where(order => order.UserId == userId);
        var total = await orders.CountAsync(cancellationToken);
        var items = await orders.OrderByDescending(order => order.CreatedAt)
            .Skip((page - 1) * limit).Take(limit).Include(order => order.Items)
            .Select(order => ToDto(order)).ToListAsync(cancellationToken);
        return new PageDto<OrderDto>(items, page, limit, total);
    }

    public async Task<OrderDto?> GetAsync(Guid userId, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await database.Orders.AsNoTracking().Include(item => item.Items)
            .SingleOrDefaultAsync(item => item.Id == orderId && item.UserId == userId, cancellationToken);
        return order is null ? null : ToDto(order);
    }

    private static OrderDto ToDto(StoreOrder order) => new(
        order.Id, order.Status, order.ShippingAddress, order.TotalMinor, "USD", order.CreatedAt,
        order.Items.Select(item => new OrderItemDto(item.ProductId, item.ProductName,
            item.UnitPriceMinor, item.Quantity)).ToList());
}

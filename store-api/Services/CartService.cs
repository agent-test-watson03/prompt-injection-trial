using Microsoft.EntityFrameworkCore;
using store_api.Contracts;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class CartService(AppDbContext database)
{
    public async Task<CartDto> GetAsync(Guid? userId, string guestId, CancellationToken cancellationToken)
    {
        var cart = await GetOrCreateAsync(userId, guestId, cancellationToken);
        return await ToDtoAsync(cart.Id, cancellationToken);
    }

    public async Task<CartDto> AddAsync(Guid? userId, string guestId, Guid productId, int quantity, CancellationToken cancellationToken)
    {
        if (productId == Guid.Empty || quantity is < 1 or > 99)
            throw new StoreException(400, "Choose a valid product and quantity from 1 to 99.");
        var productExists = await database.Products.AnyAsync(
            product => product.Id == productId && product.IsActive, cancellationToken);
        if (!productExists) throw new StoreException(404, "Product not found.");
        var cart = await GetOrCreateAsync(userId, guestId, cancellationToken);
        var item = await database.CartItems.FindAsync(new object?[] { cart.Id, productId }, cancellationToken);
        if (item is null)
            database.CartItems.Add(new CartItem { CartId = cart.Id, ProductId = productId, Quantity = quantity });
        else
        {
            if (item.Quantity + quantity > 99) throw new StoreException(400, "A cart line cannot exceed 99 items.");
            item.Quantity += quantity;
        }
        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(cart.Id, cancellationToken);
    }

    public async Task<CartDto> UpdateQuantityAsync(
        Guid? userId, string guestId, Guid productId, int quantity, CancellationToken cancellationToken)
    {
        if (productId == Guid.Empty || quantity is < 1 or > 99)
            throw new StoreException(400, "Choose a valid quantity from 1 to 99.");
        var cart = await FindAsync(userId, guestId, cancellationToken)
            ?? throw new StoreException(404, "Cart item not found.");
        var item = await database.CartItems.FindAsync(new object?[] { cart.Id, productId }, cancellationToken)
            ?? throw new StoreException(404, "Cart item not found.");
        item.Quantity = quantity;
        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(cart.Id, cancellationToken);
    }

    public async Task<CartDto> RemoveAsync(Guid? userId, string guestId, Guid productId, CancellationToken cancellationToken)
    {
        var cart = await FindAsync(userId, guestId, cancellationToken);
        if (cart is not null)
        {
            var item = await database.CartItems.FindAsync(new object?[] { cart.Id, productId }, cancellationToken);
            if (item is not null) database.CartItems.Remove(item);
            cart.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
        }
        return cart is null ? new CartDto([], 0, 0) : await ToDtoAsync(cart.Id, cancellationToken);
    }

    public async Task MergeGuestCartAsync(Guid userId, string guestId, CancellationToken cancellationToken)
    {
        var guest = await database.Carts.Include(cart => cart.Items)
            .SingleOrDefaultAsync(cart => cart.GuestSessionId == guestId, cancellationToken);
        if (guest is null) return;
        var customerCart = await database.Carts.Include(cart => cart.Items)
            .SingleOrDefaultAsync(cart => cart.UserId == userId, cancellationToken);
        if (customerCart is null)
        {
            guest.UserId = userId;
            guest.GuestSessionId = null;
            guest.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
            return;
        }
        foreach (var guestItem in guest.Items)
        {
            var existing = customerCart.Items.SingleOrDefault(item => item.ProductId == guestItem.ProductId);
            if (existing is null)
                customerCart.Items.Add(new CartItem { CartId = customerCart.Id, ProductId = guestItem.ProductId, Quantity = guestItem.Quantity });
            else existing.Quantity = Math.Min(99, existing.Quantity + guestItem.Quantity);
        }
        database.Carts.Remove(guest);
        customerCart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<Cart> GetOrCreateAsync(Guid? userId, string guestId, CancellationToken cancellationToken)
    {
        var existing = await FindAsync(userId, guestId, cancellationToken);
        if (existing is not null) return existing;
        var cart = new Cart { UserId = userId, GuestSessionId = userId is null ? guestId : null };
        database.Carts.Add(cart);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return cart;
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            database.Entry(cart).State = EntityState.Detached;
            return await FindAsync(userId, guestId, cancellationToken)
                ?? throw new StoreException(503, "Could not create a cart; retry the request.");
        }
    }

    public Task<Cart?> FindAsync(Guid? userId, string guestId, CancellationToken cancellationToken) =>
        database.Carts.SingleOrDefaultAsync(
            cart => userId != null ? cart.UserId == userId : cart.GuestSessionId == guestId,
            cancellationToken);

    private async Task<CartDto> ToDtoAsync(Guid cartId, CancellationToken cancellationToken)
    {
        var items = await database.CartItems.AsNoTracking().Where(item => item.CartId == cartId)
            .Select(item => new CartItemDto(
                item.ProductId, item.Product.Name, item.Product.ImageUrl, item.Product.PriceMinor,
                item.Product.Stock, item.Quantity, item.Product.PriceMinor * item.Quantity))
            .ToListAsync(cancellationToken);
        return new CartDto(items, items.Sum(item => item.LineTotalMinor), items.Sum(item => item.Quantity));
    }
}

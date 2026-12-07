using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public sealed class CartService(StoreDbContext database)
{
    public async Task<CartDto> GetAsync(HttpContext context, User? user, CancellationToken cancellationToken)
    {
        var cart = await CurrentCartAsync(context, user, cancellationToken);
        await database.Entry(cart).Collection(entry => entry.Items)
            .Query().Include(item => item.Product).LoadAsync(cancellationToken);
        return ToDto(cart);
    }

    public async Task<CartDto> AddAsync(
        HttpContext context,
        User? user,
        CartItemRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ProductId == Guid.Empty || request.Quantity is < 1 or > 99)
        {
            throw new StoreException(400, "invalid_cart_item", "Choose a valid product and quantity from 1 to 99.");
        }

        var product = await database.Products.SingleOrDefaultAsync(
            item => item.Id == request.ProductId, cancellationToken);
        if (product is null)
        {
            throw new StoreException(404, "product_not_found", "Product was not found.");
        }

        if (product.Stock == 0)
        {
            throw new StoreException(409, "out_of_stock", "This product is out of stock.");
        }

        var cart = await CurrentCartAsync(context, user, cancellationToken);
        var line = await database.CartItems.SingleOrDefaultAsync(
            item => item.CartId == cart.Id && item.ProductId == product.Id, cancellationToken);
        var newQuantity = (line?.Quantity ?? 0) + request.Quantity;
        if (newQuantity > 99 || newQuantity > product.Stock)
        {
            throw new StoreException(409, "quantity_unavailable", "The requested quantity is not available.");
        }

        if (line is null)
        {
            database.CartItems.Add(new CartItem
            {
                Id = Guid.NewGuid(),
                CartId = cart.Id,
                ProductId = product.Id,
                Quantity = request.Quantity
            });
        }
        else
        {
            line.Quantity = newQuantity;
        }

        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(context, user, cancellationToken);
    }

    public async Task<CartDto> SetQuantityAsync(
        HttpContext context,
        User? user,
        CartItemRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ProductId == Guid.Empty || request.Quantity is < 0 or > 99)
        {
            throw new StoreException(400, "invalid_cart_item", "Quantity must be from 0 to 99.");
        }

        var cart = await CurrentCartAsync(context, user, cancellationToken);
        var line = await database.CartItems.Include(item => item.Product)
            .SingleOrDefaultAsync(item => item.CartId == cart.Id && item.ProductId == request.ProductId,
                cancellationToken);
        if (line is null)
        {
            throw new StoreException(404, "cart_item_not_found", "This item is not in your cart.");
        }

        if (request.Quantity == 0)
        {
            database.CartItems.Remove(line);
        }
        else if (request.Quantity > line.Product!.Stock)
        {
            throw new StoreException(409, "quantity_unavailable", "The requested quantity is not available.");
        }
        else
        {
            line.Quantity = request.Quantity;
        }

        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(context, user, cancellationToken);
    }

    public async Task<CartDto> RemoveAsync(
        HttpContext context,
        User? user,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var cart = await CurrentCartAsync(context, user, cancellationToken);
        var line = await database.CartItems.SingleOrDefaultAsync(
            item => item.CartId == cart.Id && item.ProductId == productId, cancellationToken);
        if (line is not null)
        {
            database.CartItems.Remove(line);
            cart.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
        }

        return await GetAsync(context, user, cancellationToken);
    }

    public async Task MergeGuestCartAsync(HttpContext context, User user, CancellationToken cancellationToken)
    {
        if (!context.Request.Cookies.TryGetValue("guest_cart", out var guestToken) ||
            string.IsNullOrWhiteSpace(guestToken))
        {
            return;
        }

        var guestHash = HashToken(guestToken);
        var guestCart = await database.Carts.Include(cart => cart.Items)
            .SingleOrDefaultAsync(cart => cart.GuestTokenHash == guestHash, cancellationToken);
        if (guestCart is null)
        {
            return;
        }

        var userCart = await database.Carts.Include(cart => cart.Items)
            .SingleOrDefaultAsync(cart => cart.UserId == user.Id, cancellationToken);
        if (userCart is null)
        {
            guestCart.UserId = user.Id;
            guestCart.GuestTokenHash = null;
            guestCart.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            foreach (var guestItem in guestCart.Items)
            {
                var current = userCart.Items.SingleOrDefault(item => item.ProductId == guestItem.ProductId);
                if (current is null)
                {
                    userCart.Items.Add(new CartItem
                    {
                        Id = Guid.NewGuid(),
                        CartId = userCart.Id,
                        ProductId = guestItem.ProductId,
                        Quantity = Math.Min(guestItem.Quantity, 99)
                    });
                }
                else
                {
                    current.Quantity = Math.Min(current.Quantity + guestItem.Quantity, 99);
                }
            }

            database.Carts.Remove(guestCart);
            userCart.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await database.SaveChangesAsync(cancellationToken);
        context.Response.Cookies.Delete("guest_cart", new CookieOptions { Path = "/" });
    }

    private async Task<Cart> CurrentCartAsync(
        HttpContext context,
        User? user,
        CancellationToken cancellationToken)
    {
        if (user is not null)
        {
            var accountCart = await database.Carts.SingleOrDefaultAsync(
                cart => cart.UserId == user.Id, cancellationToken);
            if (accountCart is not null)
            {
                return accountCart;
            }

            var created = new Cart
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            database.Carts.Add(created);
            await database.SaveChangesAsync(cancellationToken);
            return created;
        }

        if (!context.Request.Cookies.TryGetValue("guest_cart", out var guestToken) ||
            string.IsNullOrWhiteSpace(guestToken))
        {
            guestToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            context.Response.Cookies.Append("guest_cart", guestToken, new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                Expires = DateTimeOffset.UtcNow.AddDays(30),
                IsEssential = true
            });
        }

        var tokenHash = HashToken(guestToken);
        var guestCart = await database.Carts.SingleOrDefaultAsync(
            cart => cart.GuestTokenHash == tokenHash, cancellationToken);
        if (guestCart is not null)
        {
            return guestCart;
        }

        var newCart = new Cart
        {
            Id = Guid.NewGuid(),
            GuestTokenHash = tokenHash,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.Carts.Add(newCart);
        await database.SaveChangesAsync(cancellationToken);
        return newCart;
    }

    private static CartDto ToDto(Cart cart)
    {
        var items = cart.Items.Select(item => new CartLineDto(
            item.ProductId,
            item.Product?.Name ?? "Unavailable product",
            item.Product?.ImageUrl ?? string.Empty,
            item.Product?.PriceMinor ?? 0,
            item.Quantity,
            item.Product?.Stock ?? 0)).ToArray();
        return new CartDto(items, items.Sum(item => item.UnitPriceMinor * item.Quantity));
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

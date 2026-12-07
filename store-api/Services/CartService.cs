using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;

namespace SmartStore.Api.Services;

public sealed class CartService(
    StoreDbContext database,
    EventPublisher events,
    IConfiguration configuration)
{
    private const string GuestCookie = "store_guest";

    public async Task<CartView> GetAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var cart = await GetCartAsync(context, cancellationToken);
        return ToView(cart);
    }

    public async Task<CartView> AddAsync(
        HttpContext context,
        Guid productId,
        int quantity,
        CancellationToken cancellationToken)
    {
        if (quantity is < 1 or > 99)
        {
            throw new ApiException(400, "invalid_quantity", "Quantity must be between 1 and 99.");
        }

        var cart = await GetCartAsync(context, cancellationToken);
        var product = await database.Products.FirstOrDefaultAsync(
            candidate => candidate.Id == productId && candidate.Active, cancellationToken);
        if (product is null)
        {
            throw new ApiException(404, "not_found", "Product was not found.");
        }

        var item = cart.Items.FirstOrDefault(candidate => candidate.ProductId == productId);
        var nextQuantity = (item?.Quantity ?? 0) + quantity;
        if (product.Stock < nextQuantity || nextQuantity > 99)
        {
            throw new ApiException(409, "insufficient_stock", "The requested quantity is unavailable.");
        }
        if (item is null)
        {
            cart.Items.Add(new CartItem
            {
                CartId = cart.Id,
                ProductId = productId,
                Product = product,
                Quantity = quantity
            });
        }
        else
        {
            item.Quantity = nextQuantity;
        }
        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        await PublishInteractionAsync(context, productId, "add_to_cart", cancellationToken);
        return ToView(cart);
    }

    public async Task<CartView> UpdateAsync(
        HttpContext context,
        Guid productId,
        int quantity,
        CancellationToken cancellationToken)
    {
        if (quantity is < 1 or > 99)
        {
            throw new ApiException(400, "invalid_quantity", "Quantity must be between 1 and 99.");
        }
        var cart = await GetCartAsync(context, cancellationToken);
        var item = cart.Items.FirstOrDefault(candidate => candidate.ProductId == productId);
        if (item?.Product is null)
        {
            throw new ApiException(404, "not_found", "Cart item was not found.");
        }
        if (quantity > item.Product.Stock)
        {
            throw new ApiException(409, "insufficient_stock", "The requested quantity is unavailable.");
        }
        item.Quantity = quantity;
        cart.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return ToView(cart);
    }

    public async Task<CartView> RemoveAsync(
        HttpContext context,
        Guid productId,
        CancellationToken cancellationToken)
    {
        var cart = await GetCartAsync(context, cancellationToken);
        var item = cart.Items.FirstOrDefault(candidate => candidate.ProductId == productId);
        if (item is not null)
        {
            database.CartItems.Remove(item);
            cart.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
            await PublishInteractionAsync(context, productId, "remove_from_cart", cancellationToken);
        }
        return ToView(cart);
    }

    public async Task<Cart> GetCartAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var userId = GetUserId(context.User);
        var guestId = userId.HasValue ? null : GetOrCreateGuestId(context);
        var cart = await database.Carts
            .Include(candidate => candidate.Items)
            .ThenInclude(item => item.Product)
            .ThenInclude(product => product!.Category)
            .FirstOrDefaultAsync(candidate => userId.HasValue
                ? candidate.UserId == userId
                : candidate.GuestId == guestId, cancellationToken);
        if (cart is not null)
        {
            return cart;
        }

        cart = new Cart { UserId = userId, GuestId = guestId };
        database.Carts.Add(cart);
        await database.SaveChangesAsync(cancellationToken);
        return cart;
    }

    public async Task MergeGuestCartAsync(
        HttpContext context,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var guestId = context.Request.Cookies[GuestCookie];
        if (string.IsNullOrWhiteSpace(guestId))
        {
            return;
        }
        var guest = await database.Carts.Include(cart => cart.Items)
            .ThenInclude(item => item.Product)
            .FirstOrDefaultAsync(cart => cart.GuestId == guestId, cancellationToken);
        if (guest is null)
        {
            return;
        }
        var account = await database.Carts.Include(cart => cart.Items)
            .ThenInclude(item => item.Product)
            .FirstOrDefaultAsync(cart => cart.UserId == userId, cancellationToken);
        if (account is null)
        {
            guest.UserId = userId;
            guest.GuestId = null;
        }
        else
        {
            foreach (var guestItem in guest.Items)
            {
                var available = guestItem.Product?.Stock ?? 0;
                if (available <= 0)
                {
                    continue;
                }
                var existing = account.Items.FirstOrDefault(item => item.ProductId == guestItem.ProductId);
                if (existing is null)
                {
                    account.Items.Add(new CartItem
                    {
                        CartId = account.Id,
                        ProductId = guestItem.ProductId,
                        Quantity = Math.Min(guestItem.Quantity, Math.Min(available, 99))
                    });
                }
                else
                {
                    existing.Quantity = Math.Min(available, Math.Min(99, existing.Quantity + guestItem.Quantity));
                }
            }
            account.UpdatedAt = DateTimeOffset.UtcNow;
            database.Carts.Remove(guest);
        }
        await database.SaveChangesAsync(cancellationToken);
        context.Response.Cookies.Delete(GuestCookie);
    }

    public static Guid? GetUserId(ClaimsPrincipal principal)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(userId, out var parsed) ? parsed : null;
    }

    public static CartView ToView(Cart cart)
    {
        var lines = cart.Items.Where(item => item.Product is not null)
            .Select(item => new CartLineView(
                item.ProductId,
                item.Product!.Name,
                item.Product.PriceMinor,
                item.Product.Stock,
                item.Quantity,
                item.Product.ImageUrl))
            .ToList();
        return new CartView(cart.Id, lines,
            lines.Sum(line => (long)line.Quantity * line.PriceMinor), "USD");
    }

    private string GetOrCreateGuestId(HttpContext context)
    {
        var current = context.Request.Cookies[GuestCookie];
        if (!string.IsNullOrWhiteSpace(current))
        {
            return current;
        }
        var guestId = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        context.Response.Cookies.Append(GuestCookie, guestId, new CookieOptions
        {
            HttpOnly = true,
            Secure = bool.TryParse(configuration["Auth:CookieSecure"], out var secure) && secure,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(30),
            Path = "/"
        });
        return guestId;
    }

    private async Task PublishInteractionAsync(
        HttpContext context,
        Guid productId,
        string type,
        CancellationToken cancellationToken)
    {
        var sessionId = context.Request.Cookies[GuestCookie] ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await events.PublishAsync(new StoreEvent(
            Guid.NewGuid(),
            sessionId,
            GetUserId(context.User),
            productId,
            type,
            DateTimeOffset.UtcNow), cancellationToken);
    }
}

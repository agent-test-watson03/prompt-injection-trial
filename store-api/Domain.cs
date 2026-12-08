using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Store.Api;

public sealed class StoreUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(254)] public required string Email { get; set; }
    [MaxLength(512)] public required string PasswordHash { get; set; }
    [MaxLength(20)] public required string Role { get; set; }
}

public sealed class Category
{
    [MaxLength(40)] public required string Id { get; set; }
    [MaxLength(80)] public required string Name { get; set; }
    public ICollection<Product> Products { get; set; } = [];
}

public sealed class Product
{
    [MaxLength(80)] public required string Id { get; set; }
    [MaxLength(140)] public required string Name { get; set; }
    [MaxLength(1200)] public required string Description { get; set; }
    public long PriceCents { get; set; }
    public int Stock { get; set; }
    [MaxLength(40)] public required string CategoryId { get; set; }
    [MaxLength(240)] public required string ImageUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Category? Category { get; set; }
}

public sealed class Cart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public StoreUser? User { get; set; }
    public ICollection<CartItem> Items { get; set; } = [];
}

public sealed class CartItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CartId { get; set; }
    public Cart? Cart { get; set; }
    [MaxLength(80)] public required string ProductId { get; set; }
    public Product? Product { get; set; }
    public int Quantity { get; set; }
}

public sealed class StoreOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public StoreUser? User { get; set; }
    [MaxLength(500)] public required string Address { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "confirmed";
    public long TotalCents { get; set; }
    [MaxLength(128)] public required string IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<OrderItem> Items { get; set; } = [];
}

public sealed class OrderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public StoreOrder? Order { get; set; }
    [MaxLength(80)] public required string ProductId { get; set; }
    [MaxLength(140)] public required string ProductName { get; set; }
    public long UnitPriceCents { get; set; }
    public int Quantity { get; set; }
}

public static class CommerceRules
{
    public static long CalculateTotal(IEnumerable<(long PriceCents, int Quantity)> items) =>
        items.Aggregate(0L, (total, item) => checked(total + checked(item.PriceCents * item.Quantity)));
}

public sealed class StoreDbContext(DbContextOptions<StoreDbContext> options) : DbContext(options)
{
    public DbSet<StoreUser> Users => Set<StoreUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<StoreOrder> Orders => Set<StoreOrder>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<StoreUser>().HasIndex(x => x.Email).IsUnique();
        model.Entity<Cart>().HasIndex(x => x.UserId).IsUnique();
        model.Entity<CartItem>().HasIndex(x => new { x.CartId, x.ProductId }).IsUnique();
        model.Entity<StoreOrder>().HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
        model.Entity<Product>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_Products_Stock", "\"Stock\" >= 0");
            t.HasCheckConstraint("CK_Products_Price", "\"PriceCents\" >= 0");
        });
        model.Entity<CartItem>().ToTable(t => t.HasCheckConstraint("CK_CartItems_Quantity", "\"Quantity\" BETWEEN 1 AND 99"));
        model.Entity<OrderItem>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_OrderItems_Quantity", "\"Quantity\" BETWEEN 1 AND 99");
            t.HasCheckConstraint("CK_OrderItems_Price", "\"UnitPriceCents\" >= 0");
        });
        model.Entity<Product>().HasOne(x => x.Category).WithMany(x => x.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CartItem>().HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

public static class SeedData
{
    private static readonly (string Id, string Name)[] Categories =
    [
        ("audio", "Audio"), ("home", "Home"), ("kitchen", "Kitchen"), ("outdoors", "Outdoors"),
        ("fitness", "Fitness"), ("office", "Office"), ("wearables", "Wearables"), ("games", "Games")
    ];

    public static async Task SeedAsync(StoreDbContext db, IConfiguration config)
    {
        if (!await db.Categories.AnyAsync())
        {
            db.Categories.AddRange(Categories.Select(c => new Category { Id = c.Id, Name = c.Name }));
            await db.SaveChangesAsync();
        }
        if (!await db.Products.AnyAsync())
        {
            var products = new List<Product>();
            for (var c = 0; c < Categories.Length; c++)
            for (var i = 1; i <= 25; i++)
            {
                var category = Categories[c];
                var id = c * 25 + i;
                products.Add(new Product
                {
                    Id = $"sku-{id:000}", Name = $"{category.Name} Essential {i:00}",
                    Description = $"A dependable {category.Name.ToLowerInvariant()} pick, selected for everyday use.",
                    PriceCents = 1899 + id * 137L, Stock = id % 17 == 0 ? 0 : 2 + id % 24,
                    CategoryId = category.Id, ImageUrl = "/products/product.svg",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-id % 90)
                });
            }
            db.Products.AddRange(products);
            await db.SaveChangesAsync();
        }
        var hasher = new PasswordHasher<StoreUser>();
        foreach (var (emailKey, passwordKey, role) in new[]
        {
            ("SEED_CUSTOMER_EMAIL", "SEED_CUSTOMER_PASSWORD", "Customer"),
            ("SEED_ADMIN_EMAIL", "SEED_ADMIN_PASSWORD", "Admin")
        })
        {
            var email = config[emailKey]?.Trim().ToLowerInvariant();
            var password = config[passwordKey];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || password.Length < 12)
                throw new InvalidOperationException($"{emailKey} and a 12+ character {passwordKey} are required.");
            if (!await db.Users.AnyAsync(u => u.Email == email))
            {
                var user = new StoreUser { Email = email, PasswordHash = "", Role = role };
                user.PasswordHash = hasher.HashPassword(user, password);
                db.Users.Add(user);
            }
        }
        await db.SaveChangesAsync();
    }
}

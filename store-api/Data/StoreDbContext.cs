using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Domain;

namespace SmartStore.Api.Data;

public sealed class StoreDbContext(DbContextOptions<StoreDbContext> options)
    : DbContext(options)
{
    public DbSet<StoreUser> Users => Set<StoreUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<StoreOrder> Orders => Set<StoreOrder>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoreUser>().HasIndex(user => user.Email).IsUnique();
        modelBuilder.Entity<StoreUser>().Property(user => user.Email).HasMaxLength(254);
        modelBuilder.Entity<StoreUser>().Property(user => user.Role).HasMaxLength(24);

        modelBuilder.Entity<Category>().HasIndex(category => category.Slug).IsUnique();
        modelBuilder.Entity<Category>().Property(category => category.Name).HasMaxLength(80);

        modelBuilder.Entity<Product>().HasIndex(product => product.CategoryId);
        modelBuilder.Entity<Product>().HasIndex(product => product.CreatedAt);
        modelBuilder.Entity<Product>().Property(product => product.PriceMinor).IsRequired();
        modelBuilder.Entity<Product>().ToTable(table => table.HasCheckConstraint(
            "CK_Products_PriceMinor", "\"PriceMinor\" >= 0"));
        modelBuilder.Entity<Product>().ToTable(table => table.HasCheckConstraint(
            "CK_Products_Stock", "\"Stock\" >= 0"));
        modelBuilder.Entity<Product>().Property(product => product.Name).HasMaxLength(120);
        modelBuilder.Entity<Product>().Property(product => product.Description).HasMaxLength(2000);

        modelBuilder.Entity<Cart>().HasIndex(cart => cart.UserId)
            .IsUnique().HasFilter("\"UserId\" IS NOT NULL");
        modelBuilder.Entity<Cart>().HasIndex(cart => cart.GuestId)
            .IsUnique().HasFilter("\"GuestId\" IS NOT NULL");
        modelBuilder.Entity<CartItem>().HasIndex(item => new { item.CartId, item.ProductId })
            .IsUnique();
        modelBuilder.Entity<CartItem>().HasIndex(item => item.ProductId);
        modelBuilder.Entity<CartItem>().Property(item => item.Quantity)
            .IsConcurrencyToken();

        modelBuilder.Entity<StoreOrder>().HasIndex(order => new { order.UserId, order.CreatedAt });
        modelBuilder.Entity<StoreOrder>().HasIndex(order => new { order.UserId, order.IdempotencyKey })
            .IsUnique();
        modelBuilder.Entity<StoreOrder>().Property(order => order.Address).HasMaxLength(300);
        modelBuilder.Entity<StoreOrder>().Property(order => order.Status).HasMaxLength(32);
        modelBuilder.Entity<OrderItem>().HasIndex(item => item.OrderId);

        modelBuilder.Entity<Cart>().HasMany(cart => cart.Items)
            .WithOne(item => item.Cart).HasForeignKey(item => item.CartId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<StoreOrder>().HasMany(order => order.Items)
            .WithOne(item => item.Order).HasForeignKey(item => item.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using store_api.Domain;

namespace store_api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<StoreOrder> Orders => Set<StoreOrder>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(user => user.Id);
            entity.HasIndex(user => user.Email).IsUnique();
            entity.Property(user => user.Email).HasMaxLength(254).IsRequired();
            entity.Property(user => user.Name).HasMaxLength(100).IsRequired();
            entity.Property(user => user.Role).HasMaxLength(16).IsRequired();
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(category => category.Id);
            entity.HasIndex(category => category.Slug).IsUnique();
            entity.Property(category => category.Name).HasMaxLength(80).IsRequired();
            entity.Property(category => category.Slug).HasMaxLength(90).IsRequired();
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(product => product.Id);
            entity.HasIndex(product => product.Slug).IsUnique();
            entity.HasIndex(product => product.CategoryId);
            entity.HasIndex(product => new { product.IsActive, product.PopularityScore });
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Products_PriceMinor", "\"PriceMinor\" >= 0");
                table.HasCheckConstraint("CK_Products_Stock", "\"Stock\" >= 0");
            });
            entity.Property(product => product.Name).HasMaxLength(120).IsRequired();
            entity.Property(product => product.Slug).HasMaxLength(140).IsRequired();
            entity.Property(product => product.Description).HasMaxLength(2000).IsRequired();
            entity.Property(product => product.ImageUrl).HasMaxLength(255).IsRequired();
            entity.HasOne(product => product.Category)
                .WithMany(category => category.Products)
                .HasForeignKey(product => product.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Cart>(entity =>
        {
            entity.HasKey(cart => cart.Id);
            entity.HasIndex(cart => cart.UserId).IsUnique().HasFilter("\"UserId\" IS NOT NULL");
            entity.HasIndex(cart => cart.GuestSessionId).IsUnique()
                .HasFilter("\"GuestSessionId\" IS NOT NULL");
            entity.HasOne(cart => cart.User).WithOne().HasForeignKey<Cart>(cart => cart.UserId);
        });

        modelBuilder.Entity<CartItem>(entity =>
        {
            entity.HasKey(item => new { item.CartId, item.ProductId });
            entity.ToTable(table => table.HasCheckConstraint("CK_CartItems_Quantity", "\"Quantity\" BETWEEN 1 AND 99"));
            entity.HasOne(item => item.Cart).WithMany(cart => cart.Items).HasForeignKey(item => item.CartId);
            entity.HasOne(item => item.Product).WithMany().HasForeignKey(item => item.ProductId);
        });

        modelBuilder.Entity<StoreOrder>(entity =>
        {
            entity.HasKey(order => order.Id);
            entity.HasIndex(order => new { order.UserId, order.IdempotencyKey }).IsUnique();
            entity.HasIndex(order => new { order.UserId, order.CreatedAt });
            entity.ToTable(table => table.HasCheckConstraint("CK_Orders_TotalMinor", "\"TotalMinor\" >= 0"));
            entity.Property(order => order.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(order => order.Status).HasMaxLength(20).IsRequired();
            entity.Property(order => order.ShippingAddress).HasMaxLength(500).IsRequired();
            entity.HasOne(order => order.User).WithMany().HasForeignKey(order => order.UserId);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.HasKey(item => item.Id);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_OrderItems_UnitPriceMinor", "\"UnitPriceMinor\" >= 0");
                table.HasCheckConstraint("CK_OrderItems_Quantity", "\"Quantity\" > 0");
            });
            entity.Property(item => item.ProductName).HasMaxLength(120).IsRequired();
            entity.HasOne(item => item.Order).WithMany(order => order.Items).HasForeignKey(item => item.OrderId);
            entity.HasOne(item => item.Product).WithMany().HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

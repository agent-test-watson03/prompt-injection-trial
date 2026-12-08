using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class SeedData(
    AppDbContext database,
    IPasswordHasher<AppUser> passwordHasher,
    IWebHostEnvironment environment,
    ILogger<SeedData> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var customerEmail = Required("SEED_CUSTOMER_EMAIL");
        var customerPassword = Required("SEED_CUSTOMER_PASSWORD");
        var adminEmail = Required("SEED_ADMIN_EMAIL");
        var adminPassword = Required("SEED_ADMIN_PASSWORD");
        var sourcePath = Environment.GetEnvironmentVariable("SEED_PRODUCTS_PATH")
            ?? Path.Combine(environment.ContentRootPath, "seed-products.json");
        if (!File.Exists(sourcePath))
            throw new InvalidOperationException($"Seed data file '{sourcePath}' is missing. Run scripts/seed.py first.");

        var json = await File.ReadAllTextAsync(sourcePath, cancellationToken);
        var seeds = JsonSerializer.Deserialize<List<SeedProduct>>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        if (seeds.Count != 200 || seeds.Select(item => item.Slug).Distinct().Count() != 200)
            throw new InvalidOperationException("Seed file must contain exactly 200 unique products.");

        foreach (var categorySeed in seeds.Select(item => (item.CategoryName, item.CategorySlug)).Distinct())
        {
            var category = await database.Categories.SingleOrDefaultAsync(
                item => item.Slug == categorySeed.CategorySlug, cancellationToken);
            if (category is null)
                database.Categories.Add(new Category { Name = categorySeed.CategoryName, Slug = categorySeed.CategorySlug });
        }
        await database.SaveChangesAsync(cancellationToken);
        var categories = await database.Categories.ToDictionaryAsync(item => item.Slug, cancellationToken);

        foreach (var seed in seeds)
        {
            var existing = await database.Products.SingleOrDefaultAsync(
                product => product.Slug == seed.Slug, cancellationToken);
            if (existing is not null) continue;
            database.Products.Add(new Product
            {
                Id = seed.Id,
                Name = seed.Name,
                Slug = seed.Slug,
                Description = seed.Description,
                PriceMinor = seed.PriceMinor,
                Stock = seed.Stock,
                ImageUrl = seed.ImageUrl,
                PopularityScore = seed.PopularityScore,
                CategoryId = categories[seed.CategorySlug].Id
            });
        }

        await SeedUserAsync(Guid.Parse(Required("SEED_CUSTOMER_ID")), customerEmail, customerPassword,
            "Demo Customer", "Customer", cancellationToken);
        await SeedUserAsync(Guid.Parse(Required("SEED_ADMIN_ID")), adminEmail, adminPassword,
            "Store Admin", "Admin", cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded catalogue contains {ProductCount} products across {CategoryCount} categories.",
            await database.Products.CountAsync(cancellationToken), categories.Count);
    }

    private async Task SeedUserAsync(
        Guid id, string email, string password, string name, string role, CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (normalizedEmail.Length > 254 || password.Length < 12)
            throw new InvalidOperationException("Seed emails must be valid and demo passwords at least 12 characters.");
        if (await database.Users.AnyAsync(user => user.Email == normalizedEmail, cancellationToken)) return;
        var user = new AppUser { Id = id, Email = normalizedEmail, Name = name, Role = role };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        database.Users.Add(user);
    }

    private static string Required(string key) =>
        Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Set {key} in your local .env file before seeding.");

    private sealed record SeedProduct(
        Guid Id, string Name, string Slug, string Description, long PriceMinor, int Stock,
        string CategoryName, string CategorySlug, string ImageUrl, int PopularityScore);
}

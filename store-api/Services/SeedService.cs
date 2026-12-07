using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;

namespace SmartStore.Api.Services;

public sealed class SeedService(
    StoreDbContext database,
    IPasswordHasher<StoreUser> passwordHasher,
    EventPublisher events,
    IConfiguration configuration,
    ILogger<SeedService> logger)
{
    private static readonly string[] CategoryNames =
    [
        "Home & Living", "Electronics", "Apparel", "Kitchen",
        "Outdoor", "Beauty", "Books", "Stationery"
    ];

    private static readonly string[] ProductNames =
    [
        "Arc", "Studio", "Field", "Luma", "North", "Morrow", "Common", "Slate",
        "Cove", "Foundry", "Aster", "Pine", "Line", "Tide", "Gather", "Forma",
        "Willow", "Avenue", "Orbit", "Harbor", "Sonder", "Nook", "Daybreak", "Ridge", "Cedar"
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var categoriesByName = await database.Categories.ToDictionaryAsync(
            category => category.Name, cancellationToken);
        foreach (var name in CategoryNames)
        {
            if (!categoriesByName.ContainsKey(name))
            {
                var category = new Category { Name = name, Slug = Slugify(name) };
                database.Categories.Add(category);
                categoriesByName.Add(name, category);
            }
        }
        await database.SaveChangesAsync(cancellationToken);

        var seededProducts = new List<Product>();
        var sequence = 0;
        foreach (var categoryName in CategoryNames)
        {
            var category = categoriesByName[categoryName];
            for (var index = 0; index < ProductNames.Length; index++)
            {
                var name = $"{ProductNames[index]} {ProductKind(categoryName)}";
                var existing = await database.Products.FirstOrDefaultAsync(
                    product => product.Name == name, cancellationToken);
                if (existing is not null)
                {
                    seededProducts.Add(existing);
                    sequence++;
                    continue;
                }
                var product = new Product
                {
                    Name = name,
                    Description = $"A considered everyday essential from our {categoryName.ToLowerInvariant()} collection, made for lasting use and easy care.",
                    PriceMinor = 1200 + (sequence * 173L % 45000),
                    Stock = sequence % 19 == 0 ? 0 : 4 + sequence % 28,
                    ImageUrl = $"https://picsum.photos/seed/smartstore-{sequence + 1}/800/800",
                    CategoryId = category.Id,
                    Category = category
                };
                database.Products.Add(product);
                seededProducts.Add(product);
                sequence++;
            }
        }
        await SeedUserAsync("customer@smartstore.local", "Seed:CustomerPassword", "Customer", cancellationToken);
        await SeedUserAsync("admin@smartstore.local", "Seed:AdminPassword", "Admin", cancellationToken);
        await database.SaveChangesAsync(cancellationToken);

        var activity = seededProducts.Where((_, index) => index % 5 == 0).Take(40).ToList();
        for (var index = 0; index < activity.Count; index++)
        {
            var product = activity[index];
            await events.PublishAsync(new StoreEvent(
                DeterministicEventId(index),
                $"seed-session-{index % 8:D2}-smart-store",
                null,
                product.Id,
                index % 4 == 0 ? "purchase" : "view",
                DateTimeOffset.UtcNow.AddMinutes(-index * 13)), cancellationToken);
        }
        logger.LogInformation("Seeded {ProductCount} products in {CategoryCount} categories",
            seededProducts.Count, CategoryNames.Length);
    }

    private async Task SeedUserAsync(
        string email,
        string passwordSetting,
        string role,
        CancellationToken cancellationToken)
    {
        var password = configuration[passwordSetting];
        if (string.IsNullOrWhiteSpace(password))
        {
            return;
        }
        if (password.Length < 12 || password.Length > 128)
        {
            throw new InvalidOperationException($"{passwordSetting} must be 12–128 characters.");
        }
        var existing = await database.Users.FirstOrDefaultAsync(
            user => user.Email == email, cancellationToken);
        if (existing is not null)
        {
            return;
        }
        var user = new StoreUser { Email = email, PasswordHash = "", Role = role };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        database.Users.Add(user);
    }

    private static Guid DeterministicEventId(int index)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"smart-store-seed-{index}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static string ProductKind(string category) => category switch
    {
        "Home & Living" => "home object",
        "Electronics" => "audio essential",
        "Apparel" => "everyday layer",
        "Kitchen" => "kitchen tool",
        "Outdoor" => "trail companion",
        "Beauty" => "care ritual",
        "Books" => "reading selection",
        _ => "paper good"
    };

    private static string Slugify(string value) => value.ToLowerInvariant()
        .Replace("&", "and", StringComparison.Ordinal)
        .Replace(" ", "-", StringComparison.Ordinal);
}

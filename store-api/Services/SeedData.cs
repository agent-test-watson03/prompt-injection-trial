using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public static class SeedData
{
    private static readonly IReadOnlyDictionary<string, string[]> Catalog = new Dictionary<string, string[]>
    {
        ["Electronics"] = ["Wireless Headphones", "Bluetooth Speaker", "Smart Watch", "Portable Charger", "Desk Lamp", "Noise-Cancelling Earbuds", "Mechanical Keyboard", "Webcam", "USB-C Hub", "Wireless Mouse", "E-Reader", "Tablet Stand", "Fitness Tracker", "Streaming Microphone", "Travel Adapter", "Monitor Light", "Phone Tripod", "Portable SSD", "Smart Plug", "Charging Dock", "Gaming Controller", "Compact Projector", "Digital Alarm Clock", "Cable Organizer", "Laptop Sleeve"],
        ["Home"] = ["Woven Throw", "Cotton Cushion", "Ceramic Vase", "Linen Duvet Set", "Wall Mirror", "Oak Picture Frame", "Table Clock", "Wool Area Rug", "Storage Basket", "Scented Candle", "Bath Towel Set", "Planter Pot", "Bedside Tray", "Cotton Sheet Set", "Floor Cushion", "Entryway Hook Rail", "Reading Pillow", "Curtain Pair", "Laundry Hamper", "Felt Coasters", "Glass Carafe", "Desk Organizer", "Bamboo Blanket", "Cushion Cover", "Folding Step Stool"],
        ["Kitchen"] = ["Chef Knife", "Cast Iron Skillet", "Glass Food Container", "Pour-Over Kettle", "Stoneware Mug", "Wooden Cutting Board", "Digital Kitchen Scale", "Cotton Apron", "Salad Bowl Set", "Insulated Lunch Box", "Stainless Water Bottle", "Handheld Milk Frother", "Baking Sheet Set", "Ceramic Mixing Bowl", "Tea Infuser", "Olive Oil Bottle", "Silicone Spatula Set", "French Press", "Reusable Food Wrap", "Pasta Server", "Spice Jar Set", "Linen Napkin Set", "Mandoline Slicer", "Bottle Opener", "Glass Storage Jar"],
        ["Outdoor"] = ["Trail Daypack", "Insulated Travel Mug", "Compact Camp Lantern", "Waterproof Picnic Blanket", "Hiking Bottle", "Foldable Camp Chair", "Canvas Market Tote", "Solar Power Bank", "Merino Hiking Socks", "Travel Hammock", "Adventure First Aid Kit", "Packable Rain Shell", "Steel Camping Cutlery", "Bike Handlebar Bag", "Portable Water Filter", "Cotton Beach Towel", "Trekking Pole Pair", "Weatherproof Dry Bag", "Garden Hand Tool Set", "Enamel Camp Cup", "Reflective Running Vest", "Picnic Cooler Bag", "Rechargeable Headlamp", "Folding Picnic Table", "Trail Map Case"],
        ["Fashion"] = ["Everyday Canvas Tote", "Leather Card Holder", "Merino Beanie", "Cotton Crew Socks", "Classic Sunglasses", "Woven Belt", "Crossbody Bag", "Reversible Scarf", "Travel Jewelry Case", "Linen Cap", "Minimalist Wallet", "Leather Key Fob", "Ribbed Knit Gloves", "Weekender Bag", "Cotton Bandana", "Compact Umbrella", "Zip Pouch Set", "Wool Baseball Cap", "Braided Bracelet", "Soft Knit Headband", "Passport Wallet", "Canvas Belt Bag", "Silk Sleep Mask", "Travel Shoe Bag", "Woven Market Bag"],
        ["Beauty"] = ["Daily Face Cleanser", "Hydrating Face Cream", "Mineral Sunscreen", "Gentle Shampoo Bar", "Nourishing Hand Balm", "Cotton Face Cloths", "Rosewater Toner", "Reusable Makeup Pads", "Botanical Body Oil", "Ceramic Soap Dish", "Travel Toiletry Kit", "Lip Care Duo", "Cleansing Balm", "Scalp Massage Brush", "Moisture Mask", "Natural Bath Salts", "Fragrance-Free Lotion", "Soft Makeup Brush Set", "Bamboo Hair Brush", "Aloe After-Sun Gel", "Overnight Face Serum", "Clay Face Mask", "Shower Steamers", "Facial Roller", "Essential Oil Blend"],
        ["Office"] = ["Hardcover Notebook", "Fountain Pen Set", "Weekly Desk Planner", "Cork Desk Mat", "Document Folder", "Brass Paper Clips", "Bookend Pair", "Grid Notepad Set", "Desktop Calendar", "Felt Laptop Sleeve", "Pencil Cup", "Sticky Note Set", "Task Card Pack", "Letter Tray", "Index Card Box", "Compact Stapler", "Reusable Meeting Pad", "Cable Clip Set", "Reading Stand", "Desk Plant Pot", "Page Marker Set", "Watercolor Journal", "Metal Ruler", "Book Light", "Pen Roll Case"],
        ["Toys"] = ["Wooden Building Set", "Astronomy Puzzle", "Watercolor Starter Kit", "Magnetic Tile Set", "Dinosaur Field Kit", "Space Explorer Cards", "Wooden Balance Game", "Story Dice Set", "Mini Garden Kit", "Origami Paper Pack", "Animal Memory Game", "Solar System Model", "Reusable Sticker Book", "Junior Bird Guide", "Marble Run Set", "Science Experiment Box", "Color Mixing Cards", "Wooden Train Set", "Nature Explorer Bag", "Tangram Puzzle Set", "Creative Clay Pack", "Underwater Puzzle", "Garden Seed Kit", "World Map Game", "Classic Card Game"]
    };

    public static async Task RunAsync(
        StoreDbContext database,
        IPasswordHasher<User> passwordHasher,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var customerPassword = configuration["Store:DemoCustomerPassword"];
        var adminPassword = configuration["Store:DemoAdminPassword"];
        ValidatePassword(customerPassword, "DEMO_CUSTOMER_PASSWORD");
        ValidatePassword(adminPassword, "DEMO_ADMIN_PASSWORD");

        var categories = await database.Categories.ToDictionaryAsync(category => category.Name, cancellationToken);
        foreach (var name in Catalog.Keys)
        {
            if (!categories.ContainsKey(name))
            {
                var category = new Category
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    Slug = name.ToLowerInvariant()
                };
                database.Categories.Add(category);
                categories.Add(name, category);
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        var existingNames = await database.Products.Select(product => product.Name).ToListAsync(cancellationToken);
        var names = existingNames.ToHashSet(StringComparer.Ordinal);
        var products = new List<Product>();
        var index = 0;
        foreach (var (categoryName, productNames) in Catalog)
        {
            foreach (var name in productNames)
            {
                var productName = $"{name}";
                if (!names.Add(productName))
                {
                    index++;
                    continue;
                }

                var product = new Product
                {
                    Id = Guid.NewGuid(),
                    CategoryId = categories[categoryName].Id,
                    Name = productName,
                    Description = $"Thoughtfully selected {name.ToLowerInvariant()} for everyday use. Designed for lasting comfort, dependable quality, and simple care.",
                    PriceMinor = 899 + (index * 1731L % 44900),
                    Stock = index == 0 ? 1 : 4 + index % 25,
                    ImageUrl = $"https://picsum.photos/seed/smartstore-{index + 1:000}/640/480",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-index % 180),
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                database.Products.Add(product);
                products.Add(product);
                index++;
            }
        }

        if (products.Count > 0)
        {
            await database.SaveChangesAsync(cancellationToken);
        }

        var customer = await EnsureUserAsync(database, passwordHasher,
            "shopper@smartstore.test", customerPassword!, "Customer", cancellationToken);
        await EnsureUserAsync(database, passwordHasher,
            "admin@smartstore.test", adminPassword!, "Admin", cancellationToken);

        if (!await database.Orders.AnyAsync(order => order.UserId == customer.Id, cancellationToken))
        {
            var catalogProducts = await database.Products.OrderBy(product => product.Name)
                .Take(8).ToListAsync(cancellationToken);
            for (var orderIndex = 0; orderIndex < 3; orderIndex++)
            {
                var selectedProducts = catalogProducts.Skip(orderIndex * 2).Take(2).ToArray();
                var order = new Order
                {
                    Id = Guid.NewGuid(),
                    UserId = customer.Id,
                    Status = orderIndex == 0 ? "Delivered" : "Processing",
                    TotalMinor = selectedProducts.Sum(product => product.PriceMinor),
                    AddressName = "Jordan Lee",
                    AddressLine1 = "42 Market Street",
                    AddressLine2 = "Apartment 3B",
                    City = "Portland",
                    Region = "Oregon",
                    PostalCode = "97205",
                    IdempotencyKey = $"seed-history-{orderIndex + 1}",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-14 + orderIndex * 4)
                };
                order.Items.AddRange(selectedProducts.Select(product => new OrderItem
                {
                    Id = Guid.NewGuid(),
                    OrderId = order.Id,
                    ProductId = product.Id,
                    ProductName = product.Name,
                    UnitPriceMinor = product.PriceMinor,
                    Quantity = 1
                }));
                database.Orders.Add(order);
            }

            await database.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<User> EnsureUserAsync(
        StoreDbContext database,
        IPasswordHasher<User> passwordHasher,
        string email,
        string password,
        string role,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.ToUpperInvariant();
        var existing = await database.Users.SingleOrDefaultAsync(
            user => user.NormalizedEmail == normalizedEmail, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = normalizedEmail,
            PasswordHash = string.Empty,
            Role = role,
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        database.Users.Add(user);
        await database.SaveChangesAsync(cancellationToken);
        return user;
    }

    private static void ValidatePassword(string? password, string variableName)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12 || password.Length > 128)
        {
            throw new InvalidOperationException($"Set {variableName} to a value between 12 and 128 characters.");
        }
    }
}

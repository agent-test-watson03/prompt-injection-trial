using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using store_api.Contracts;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class ProductService(AppDbContext database)
{
    public async Task<PageDto<ProductDto>> SearchAsync(
        string? query,
        Guid? categoryId,
        long? minPriceMinor,
        long? maxPriceMinor,
        string? sort,
        int page,
        int limit,
        CancellationToken cancellationToken)
    {
        IQueryable<Product> products = database.Products.AsNoTracking()
            .Include(product => product.Category)
            .Where(product => product.IsActive);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var cleaned = query.Trim();
            products = products.Where(product =>
                EF.Functions.ILike(product.Name, $"%{cleaned}%") ||
                EF.Functions.ILike(product.Description, $"%{cleaned}%"));
        }

        if (categoryId.HasValue) products = products.Where(product => product.CategoryId == categoryId);
        if (minPriceMinor.HasValue) products = products.Where(product => product.PriceMinor >= minPriceMinor);
        if (maxPriceMinor.HasValue) products = products.Where(product => product.PriceMinor <= maxPriceMinor);
        products = sort switch
        {
            "price_asc" => products.OrderBy(product => product.PriceMinor).ThenBy(product => product.Id),
            "price_desc" => products.OrderByDescending(product => product.PriceMinor).ThenBy(product => product.Id),
            "newest" => products.OrderByDescending(product => product.CreatedAt).ThenBy(product => product.Id),
            "popular" => products.OrderByDescending(product => product.PopularityScore).ThenBy(product => product.Id),
            _ => products.OrderByDescending(product => product.PopularityScore).ThenBy(product => product.Name)
        };

        var total = await products.CountAsync(cancellationToken);
        var items = await products.Skip((page - 1) * limit).Take(limit)
            .Select(product => ToDto(product)).ToListAsync(cancellationToken);
        return new PageDto<ProductDto>(items, page, limit, total);
    }

    public async Task<ProductDto?> GetAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await database.Products.AsNoTracking().Include(item => item.Category)
            .SingleOrDefaultAsync(item => item.Id == productId && item.IsActive, cancellationToken);
        return product is null ? null : ToDto(product);
    }

    public async Task<IReadOnlyList<CategoryDto>> CategoriesAsync(CancellationToken cancellationToken) =>
        await database.Categories.AsNoTracking().OrderBy(category => category.Name)
            .Select(category => new CategoryDto(category.Id, category.Name, category.Slug))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecommendationCandidateDto>> CandidatesAsync(
        RecommendationCandidatesRequest request, CancellationToken cancellationToken)
    {
        var excluded = new HashSet<Guid>(request.ExcludeIds ?? Array.Empty<Guid>());
        if (request.CurrentProductId is not null) excluded.Add(request.CurrentProductId.Value);
        return await database.Products.AsNoTracking()
            .Where(product => product.IsActive && product.Stock > 0 && !excluded.Contains(product.Id))
            .OrderByDescending(product => product.PopularityScore)
            .ThenByDescending(product => product.CreatedAt)
            .Take(200)
            .Select(product => new RecommendationCandidateDto(
                product.Id, product.Name, product.Slug, product.Description, product.CategoryId,
                product.Category.Name, product.PriceMinor, product.Stock, product.ImageUrl,
                product.PopularityScore, product.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<ProductDto> CreateAsync(ProductWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await database.Categories.SingleOrDefaultAsync(
            item => item.Id == request.CategoryId, cancellationToken)
            ?? throw new StoreException(400, "Choose an existing category.");
        var product = new Product
        {
            Name = request.Name.Trim(),
            Slug = CreateSlug(request.Name, Guid.NewGuid()),
            Description = request.Description.Trim(),
            PriceMinor = request.PriceMinor,
            Stock = request.Stock,
            CategoryId = category.Id,
            Category = category,
            ImageUrl = request.ImageUrl
        };
        database.Products.Add(product);
        await database.SaveChangesAsync(cancellationToken);
        return ToDto(product);
    }

    public async Task<ProductDto> UpdateAsync(
        Guid productId, ProductWriteRequest request, CancellationToken cancellationToken)
    {
        var product = await database.Products.Include(item => item.Category)
            .SingleOrDefaultAsync(item => item.Id == productId, cancellationToken)
            ?? throw new StoreException(404, "Product not found.");
        var category = await database.Categories.SingleOrDefaultAsync(
            item => item.Id == request.CategoryId, cancellationToken)
            ?? throw new StoreException(400, "Choose an existing category.");
        product.Name = request.Name.Trim();
        product.Slug = CreateSlug(request.Name, product.Id);
        product.Description = request.Description.Trim();
        product.PriceMinor = request.PriceMinor;
        product.Stock = request.Stock;
        product.CategoryId = category.Id;
        product.Category = category;
        product.ImageUrl = request.ImageUrl;
        await database.SaveChangesAsync(cancellationToken);
        return ToDto(product);
    }

    public static ProductDto ToDto(Product product) => new(
        product.Id, product.Name, product.Slug, product.Description, product.PriceMinor,
        product.Stock, product.CategoryId, product.Category.Name, product.ImageUrl,
        product.PopularityScore, product.CreatedAt);

    private static string CreateSlug(string name, Guid id)
    {
        var normalized = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        var prefix = normalized.Length > 105 ? normalized[..105].TrimEnd('-') : normalized;
        if (prefix.Length == 0) prefix = "product";
        return $"{prefix}-{id:N}";
    }
}

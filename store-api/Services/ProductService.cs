using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public sealed class ProductService(StoreDbContext database)
{
    public const int PageSize = 20;
    private static readonly HashSet<string> SortOptions =
        ["name", "price-asc", "price-desc", "newest", "popular"];

    public async Task<PageResult<ProductDto>> ListAsync(
        string? search,
        Guid? categoryId,
        long? minPrice,
        long? maxPrice,
        string sort,
        int page,
        CancellationToken cancellationToken)
    {
        if (!SortOptions.Contains(sort) || page < 1 || page > 1000 ||
            minPrice < 0 || maxPrice < 0 || (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice))
        {
            throw new StoreException(400, "invalid_query", "Use valid filters, sort order, and page number.");
        }

        IQueryable<Product> query = database.Products.AsNoTracking().Include(product => product.Category);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 120)
            {
                throw new StoreException(400, "invalid_search", "Search text must be at most 120 characters.");
            }

            query = query.Where(product =>
                EF.Functions.ILike(product.Name, $"%{term}%") ||
                EF.Functions.ILike(product.Description, $"%{term}%"));
        }

        if (categoryId.HasValue)
        {
            query = query.Where(product => product.CategoryId == categoryId.Value);
        }

        if (minPrice.HasValue)
        {
            query = query.Where(product => product.PriceMinor >= minPrice.Value);
        }

        if (maxPrice.HasValue)
        {
            query = query.Where(product => product.PriceMinor <= maxPrice.Value);
        }

        var total = await query.CountAsync(cancellationToken);
        List<Product> products;
        if (sort == "popular")
        {
            var rankedIds = await database.OrderItems.AsNoTracking()
                .GroupBy(item => item.ProductId)
                .Select(group => new { ProductId = group.Key, Quantity = group.Sum(item => item.Quantity) })
                .OrderByDescending(item => item.Quantity)
                .ThenBy(item => item.ProductId)
                .Skip((page - 1) * PageSize)
                .Take(PageSize)
                .Select(item => item.ProductId)
                .ToListAsync(cancellationToken);
            var ranks = rankedIds.Select((id, index) => new { id, index })
                .ToDictionary(entry => entry.id, entry => entry.index);
            products = await query.Where(product => rankedIds.Contains(product.Id)).ToListAsync(cancellationToken);
            products.Sort((left, right) => ranks[left.Id].CompareTo(ranks[right.Id]));
        }
        else
        {
            query = sort switch
            {
                "name" => query.OrderBy(product => product.Name).ThenBy(product => product.Id),
                "price-asc" => query.OrderBy(product => product.PriceMinor).ThenBy(product => product.Id),
                "price-desc" => query.OrderByDescending(product => product.PriceMinor).ThenBy(product => product.Id),
                _ => query.OrderByDescending(product => product.CreatedAt).ThenBy(product => product.Id)
            };
            products = await query.Skip((page - 1) * PageSize).Take(PageSize)
                .ToListAsync(cancellationToken);
        }

        return new PageResult<ProductDto>(products.Select(ToDto).ToArray(), page, PageSize, total);
    }

    public async Task<IReadOnlyList<ProductDto>> CatalogSnapshotAsync(CancellationToken cancellationToken) =>
        await database.Products.AsNoTracking().Include(product => product.Category)
            .OrderBy(product => product.Id).Take(200)
            .Select(product => new ProductDto(
                product.Id,
                product.Name,
                product.Description,
                product.CategoryId,
                product.Category!.Name,
                product.PriceMinor,
                product.Stock,
                product.ImageUrl))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ProductDto>> CatalogSnapshotAsync(CancellationToken cancellationToken) =>
        await database.Products.AsNoTracking().Include(product => product.Category)
            .OrderBy(product => product.Name).ThenBy(product => product.Id).Take(200)
            .Select(product => new ProductDto(
                product.Id,
                product.Name,
                product.Description,
                product.CategoryId,
                product.Category!.Name,
                product.PriceMinor,
                product.Stock,
                product.ImageUrl))
            .ToListAsync(cancellationToken);

    public async Task<ProductDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var product = await database.Products.AsNoTracking().Include(item => item.Category)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return product is null
            ? throw new StoreException(404, "product_not_found", "Product was not found.")
            : ToDto(product);
    }

    public async Task<ProductDto> CreateAsync(ProductWriteRequest request, CancellationToken cancellationToken)
    {
        await ValidateWriteAsync(request, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description.Trim(),
            CategoryId = request.CategoryId,
            PriceMinor = request.PriceMinor,
            Stock = request.Stock,
            ImageUrl = request.ImageUrl,
            CreatedAt = now,
            UpdatedAt = now
        };
        database.Products.Add(product);
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(product.Id, cancellationToken);
    }

    public async Task<ProductDto> UpdateAsync(
        Guid id,
        ProductWriteRequest request,
        CancellationToken cancellationToken)
    {
        await ValidateWriteAsync(request, cancellationToken);
        var product = await database.Products.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (product is null)
        {
            throw new StoreException(404, "product_not_found", "Product was not found.");
        }

        product.Name = request.Name.Trim();
        product.Description = request.Description.Trim();
        product.CategoryId = request.CategoryId;
        product.PriceMinor = request.PriceMinor;
        product.Stock = request.Stock;
        product.ImageUrl = request.ImageUrl;
        product.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(product.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<CategoryDto>> CategoriesAsync(CancellationToken cancellationToken) =>
        await database.Categories.AsNoTracking().OrderBy(category => category.Name)
            .Select(category => new CategoryDto(category.Id, category.Name, category.Slug))
            .ToListAsync(cancellationToken);

    private async Task ValidateWriteAsync(ProductWriteRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Description) ||
            request.Name.Trim().Length is < 2 or > 160 || request.Description.Trim().Length > 2000 ||
            request.PriceMinor < 0 || request.PriceMinor > 100_000_000 || request.Stock is < 0 or > 1_000_000)
        {
            throw new StoreException(400, "invalid_product", "Check the product name, description, price, and stock.");
        }

        if (!Uri.TryCreate(request.ImageUrl, UriKind.Absolute, out var imageUri) ||
            imageUri.Scheme != Uri.UriSchemeHttps ||
            imageUri.Host is not ("picsum.photos" or "images.unsplash.com"))
        {
            throw new StoreException(400, "invalid_image_url", "Use an HTTPS image from picsum.photos or images.unsplash.com.");
        }

        if (!await database.Categories.AnyAsync(category => category.Id == request.CategoryId, cancellationToken))
        {
            throw new StoreException(400, "invalid_category", "Choose an existing product category.");
        }
    }

    private static ProductDto ToDto(Product product) => new(
        product.Id,
        product.Name,
        product.Description,
        product.CategoryId,
        product.Category?.Name ?? string.Empty,
        product.PriceMinor,
        product.Stock,
        product.ImageUrl);
}

using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;

namespace SmartStore.Api.Services;

public sealed class ProductService(StoreDbContext database)
{
    public async Task<ProductPage> ListAsync(
        string? query,
        Guid? categoryId,
        long? minPrice,
        long? maxPrice,
        string sort,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > 40 || minPrice < 0 || maxPrice < 0
            || (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice))
        {
            throw new ApiException(400, "invalid_query", "Check the search filters and pagination values.");
        }

        IQueryable<Domain.Product> products = database.Products.AsNoTracking()
            .Where(product => product.Active);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            if (term.Length > 200)
            {
                throw new ApiException(400, "invalid_query", "Search text must be 200 characters or fewer.");
            }
            products = products.Where(product =>
                product.Name.Contains(term) || product.Description.Contains(term));
        }
        if (categoryId.HasValue)
        {
            products = products.Where(product => product.CategoryId == categoryId.Value);
        }
        if (minPrice.HasValue)
        {
            products = products.Where(product => product.PriceMinor >= minPrice.Value);
        }
        if (maxPrice.HasValue)
        {
            products = products.Where(product => product.PriceMinor <= maxPrice.Value);
        }

        var total = await products.CountAsync(cancellationToken);
        products = sort switch
        {
            "price_asc" => products.OrderBy(product => product.PriceMinor).ThenBy(product => product.Id),
            "price_desc" => products.OrderByDescending(product => product.PriceMinor).ThenBy(product => product.Id),
            "newest" => products.OrderByDescending(product => product.CreatedAt).ThenBy(product => product.Id),
            "relevance" => products.OrderBy(product => product.Name).ThenBy(product => product.Id),
            _ => throw new ApiException(400, "invalid_sort", "Choose a supported sort order.")
        };

        var pageItems = await products
            .Include(product => product.Category)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(product => new ProductView(
                product.Id,
                product.Name,
                product.Description,
                product.PriceMinor,
                product.Currency,
                product.Stock,
                product.CategoryId,
                product.Category!.Name,
                product.ImageUrl))
            .ToListAsync(cancellationToken);
        return new ProductPage(pageItems, page, pageSize, total);
    }

    public async Task<ProductView> GetAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await database.Products.AsNoTracking()
            .Include(candidate => candidate.Category)
            .FirstOrDefaultAsync(candidate => candidate.Id == productId && candidate.Active, cancellationToken);
        return product is null
            ? throw new ApiException(404, "not_found", "Product was not found.")
            : ToView(product);
    }

    public static ProductView ToView(Domain.Product product) => new(
        product.Id,
        product.Name,
        product.Description,
        product.PriceMinor,
        product.Currency,
        product.Stock,
        product.CategoryId,
        product.Category?.Name ?? string.Empty,
        product.ImageUrl);
}

using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class ProductEndpoints
{
    public static RouteGroupBuilder MapProductEndpoints(this RouteGroupBuilder routes)
    {
        routes.MapGet("/products", async (
            string? q,
            Guid? category,
            long? minPrice,
            long? maxPrice,
            string? sort,
            int? page,
            int? pageSize,
            ProductService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.ListAsync(
                q, category, minPrice, maxPrice, sort ?? "relevance",
                page ?? 1, pageSize ?? 20, cancellationToken);
            return Results.Ok(result);
        });

        routes.MapGet("/products/{productId:guid}", async (
            Guid productId,
            ProductService service,
            CancellationToken cancellationToken) =>
            Results.Ok(await service.GetAsync(productId, cancellationToken)));

        routes.MapGet("/categories", async (
            StoreDbContext database,
            CancellationToken cancellationToken) =>
        {
            var categories = await database.Categories.AsNoTracking()
                .OrderBy(category => category.Name)
                .Select(category => new
                {
                    category.Id,
                    category.Name,
                    category.Slug
                })
                .ToListAsync(cancellationToken);
            return Results.Ok(categories);
        });
        return routes;
    }
}

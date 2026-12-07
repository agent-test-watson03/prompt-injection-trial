using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder routes)
    {
        var admin = routes.MapGroup("/admin").RequireAuthorization(policy => policy.RequireRole("Admin"));
        admin.MapPost("/products", async (
            ProductWriteRequest request,
            StoreDbContext database,
            CancellationToken cancellationToken) =>
        {
            Validate(request);
            var categoryExists = await database.Categories.AnyAsync(
                category => category.Id == request.CategoryId, cancellationToken);
            if (!categoryExists)
            {
                throw new ApiException(400, "invalid_category", "Choose an existing category.");
            }
            var product = new Product
            {
                Name = request.Name.Trim(),
                Description = request.Description.Trim(),
                PriceMinor = request.PriceMinor,
                Stock = request.Stock,
                CategoryId = request.CategoryId,
                ImageUrl = request.ImageUrl.Trim()
            };
            database.Products.Add(product);
            await database.SaveChangesAsync(cancellationToken);
            await database.Entry(product).Reference(candidate => candidate.Category).LoadAsync(cancellationToken);
            return Results.Created($"/api/v1/products/{product.Id:D}", ProductService.ToView(product));
        });

        admin.MapPut("/products/{productId:guid}", async (
            Guid productId,
            ProductWriteRequest request,
            StoreDbContext database,
            CancellationToken cancellationToken) =>
        {
            Validate(request);
            var product = await database.Products.Include(candidate => candidate.Category)
                .FirstOrDefaultAsync(candidate => candidate.Id == productId, cancellationToken)
                ?? throw new ApiException(404, "not_found", "Product was not found.");
            if (!await database.Categories.AnyAsync(
                category => category.Id == request.CategoryId, cancellationToken))
            {
                throw new ApiException(400, "invalid_category", "Choose an existing category.");
            }
            product.Name = request.Name.Trim();
            product.Description = request.Description.Trim();
            product.PriceMinor = request.PriceMinor;
            product.Stock = request.Stock;
            product.CategoryId = request.CategoryId;
            product.ImageUrl = request.ImageUrl.Trim();
            await database.SaveChangesAsync(cancellationToken);
            await database.Entry(product).Reference(candidate => candidate.Category).LoadAsync(cancellationToken);
            return Results.Ok(ProductService.ToView(product));
        });

        admin.MapPut("/products/{productId:guid}/stock", async (
            Guid productId,
            StockWriteRequest request,
            StoreDbContext database,
            CancellationToken cancellationToken) =>
        {
            if (request.Stock < 0)
            {
                throw new ApiException(400, "invalid_stock", "Stock cannot be negative.");
            }
            var changed = await database.Products
                .Where(product => product.Id == productId)
                .ExecuteUpdateAsync(update => update.SetProperty(
                    product => product.Stock, request.Stock), cancellationToken);
            if (changed == 0)
            {
                throw new ApiException(404, "not_found", "Product was not found.");
            }
            return Results.NoContent();
        });
        return routes;
    }

    private static void Validate(ProductWriteRequest request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(
            request, new ValidationContext(request), results, validateAllProperties: true))
        {
            throw new ApiException(400, "invalid_product", "Check the product fields and try again.");
        }
    }
}

public sealed record StockWriteRequest(int Stock);

using System.Security.Cryptography;
using System.Text;
using SmartStore.Api.Models;
using SmartStore.Api.Services;

namespace SmartStore.Api.Endpoints;

public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/categories", async (
            ProductService products,
            CancellationToken cancellationToken) =>
            Results.Ok(await products.CategoriesAsync(cancellationToken)));

        endpoints.MapGet("/api/products", async (
            HttpContext context,
            ProductService products,
            CancellationToken cancellationToken) =>
        {
            var query = context.Request.Query;
            var page = ParseInt(query["page"], 1, "page");
            var category = ParseGuid(query["category"], "category");
            var minPrice = ParseLong(query["minPrice"], "minPrice");
            var maxPrice = ParseLong(query["maxPrice"], "maxPrice");
            var result = await products.ListAsync(
                query["q"], category, minPrice, maxPrice,
                query["sort"].FirstOrDefault() ?? "newest", page, cancellationToken);
            return Results.Ok(result);
        });

        endpoints.MapGet("/api/products/trending", async (
            ProductService products,
            CancellationToken cancellationToken) =>
            Results.Ok(await products.ListAsync(null, null, null, null, "popular", 1, cancellationToken)));

        endpoints.MapGet("/api/products/{id:guid}", async (
            Guid id,
            ProductService products,
            CancellationToken cancellationToken) =>
            Results.Ok(await products.GetAsync(id, cancellationToken)));

        endpoints.MapPost("/api/admin/products", async (
            ProductWriteRequest request,
            HttpContext context,
            AuthService auth,
            ProductService products,
            CancellationToken cancellationToken) =>
        {
            await RequireAdminAsync(context, auth);
            var product = await products.CreateAsync(request, cancellationToken);
            return Results.Created($"/api/products/{product.Id}", product);
        });

        endpoints.MapPut("/api/admin/products/{id:guid}", async (
            Guid id,
            ProductWriteRequest request,
            HttpContext context,
            AuthService auth,
            ProductService products,
            CancellationToken cancellationToken) =>
        {
            await RequireAdminAsync(context, auth);
            return Results.Ok(await products.UpdateAsync(id, request, cancellationToken));
        });

        return endpoints;
    }

    private static int ParseInt(string? value, int defaultValue, string name)
    {
        if (string.IsNullOrEmpty(value))
        {
            return defaultValue;
        }

        return int.TryParse(value, out var parsed)
            ? parsed
            : throw new StoreException(400, "invalid_query", $"{name} must be a number.");
    }

    private static Guid? ParseGuid(string? value, string name)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return Guid.TryParse(value, out var parsed)
            ? parsed
            : throw new StoreException(400, "invalid_query", $"{name} must be a valid identifier.");
    }

    private static long? ParseLong(string? value, string name)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return long.TryParse(value, out var parsed)
            ? parsed
            : throw new StoreException(400, "invalid_query", $"{name} must be a number of cents.");
    }

    private static async Task RequireAdminAsync(HttpContext context, AuthService auth)
    {
        var user = await auth.CurrentUserAsync(context);
        if (user is null)
        {
            throw new StoreException(401, "unauthenticated", "Sign in to continue.");
        }

        if (user.Role != "Admin")
        {
            throw new StoreException(403, "forbidden", "Administrator access is required.");
        }
    }
}

using System.ComponentModel.DataAnnotations;

namespace store_api.Contracts;

public sealed record ProductDto(
    Guid Id,
    string Name,
    string Slug,
    string Description,
    long PriceMinor,
    int Stock,
    Guid CategoryId,
    string CategoryName,
    string ImageUrl,
    int PopularityScore,
    DateTimeOffset CreatedAt);

public sealed record CategoryDto(Guid Id, string Name, string Slug);

public sealed record PageDto<T>(IReadOnlyList<T> Items, int Page, int Limit, int Total);

public sealed record CartItemDto(
    Guid ProductId,
    string Name,
    string ImageUrl,
    long UnitPriceMinor,
    int Stock,
    int Quantity,
    long LineTotalMinor);

public sealed record CartDto(IReadOnlyList<CartItemDto> Items, long TotalMinor, int ItemCount);

public sealed record OrderItemDto(Guid ProductId, string Name, long UnitPriceMinor, int Quantity);

public sealed record OrderDto(
    Guid Id,
    string Status,
    string ShippingAddress,
    long TotalMinor,
    string Currency,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderItemDto> Items);

public sealed record RegisterRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required, MinLength(12), MaxLength(128)] string Password,
    [Required, MinLength(1), MaxLength(100)] string Name);

public sealed record LoginRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required, MinLength(1), MaxLength(128)] string Password);

public sealed record AddCartItemRequest(
    [Required] Guid ProductId,
    [Range(1, 99)] int Quantity);

public sealed record CartQuantityRequest([Range(1, 99)] int Quantity);

public sealed record CheckoutRequest(
    [Required, MinLength(8), MaxLength(500)] string ShippingAddress,
    [Required, RegularExpression("^(success|failure)$")] string PaymentOutcome);

public sealed record ProductWriteRequest(
    [Required, MinLength(1), MaxLength(120)] string Name,
    [Required, MinLength(1), MaxLength(2000)] string Description,
    [Range(0, 99999999)] long PriceMinor,
    [Range(0, 100000)] int Stock,
    [Required] Guid CategoryId,
    [Required, RegularExpression("^/products/[a-zA-Z0-9_/-]+\\.svg$")] string ImageUrl);

public sealed record UserDto(Guid Id, string Email, string Name, string Role);

public sealed record RecommendationCandidateDto(
    Guid Id,
    string Name,
    string Slug,
    string Description,
    Guid CategoryId,
    string CategoryName,
    long PriceMinor,
    int Stock,
    string ImageUrl,
    int PopularityScore,
    DateTimeOffset CreatedAt);

public sealed record RecommendationCandidatesRequest(IReadOnlyList<Guid>? ExcludeIds, Guid? CurrentProductId);

public static class RequestValidation
{
    public static string? Product(ProductWriteRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 120)
            return "Product name must be 1–120 characters.";
        if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Length > 2000)
            return "Product description must be 1–2,000 characters.";
        if (request.PriceMinor is < 0 or > 500_000_000 || request.Stock is < 0 or > 1_000_000)
            return "Price or stock is outside the allowed range.";
        if (request.CategoryId == Guid.Empty)
            return "Choose an existing category.";
        if (string.IsNullOrWhiteSpace(request.ImageUrl) ||
            !request.ImageUrl.StartsWith("/products/", StringComparison.Ordinal) ||
            request.ImageUrl.Contains("..", StringComparison.Ordinal))
            return "Product images must use a safe local /products/ path.";
        return null;
    }
}

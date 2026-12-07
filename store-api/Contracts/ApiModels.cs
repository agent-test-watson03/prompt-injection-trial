using System.ComponentModel.DataAnnotations;

namespace SmartStore.Api.Contracts;

public sealed record CredentialsRequest(
    [property: Required, EmailAddress, MaxLength(254)] string Email,
    [property: Required, MinLength(12), MaxLength(128)] string Password);

public sealed record ProductWriteRequest(
    [property: Required, MinLength(2), MaxLength(120)] string Name,
    [property: Required, MinLength(8), MaxLength(2000)] string Description,
    [property: Range(1, long.MaxValue)] long PriceMinor,
    [property: Range(0, int.MaxValue)] int Stock,
    Guid CategoryId,
    [property: Required, Url, MaxLength(500)] string ImageUrl);

public sealed record AddCartItemRequest(
    Guid ProductId,
    [property: Range(1, 99)] int Quantity);

public sealed record UpdateCartItemRequest(
    [property: Range(1, 99)] int Quantity);

public sealed record CheckoutRequest(
    [property: Required, MinLength(5), MaxLength(300)] string Address,
    [property: Required] string PaymentResult);

public sealed record ProductView(
    Guid Id,
    string Name,
    string Description,
    long PriceMinor,
    string Currency,
    int Stock,
    Guid CategoryId,
    string CategoryName,
    string ImageUrl);

public sealed record ProductPage(
    IReadOnlyList<ProductView> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record CartLineView(
    Guid ProductId,
    string ProductName,
    long PriceMinor,
    int Stock,
    int Quantity,
    string ImageUrl);

public sealed record CartView(
    Guid Id,
    IReadOnlyList<CartLineView> Items,
    long TotalMinor,
    string Currency);

public sealed record OrderLineView(
    Guid ProductId,
    string ProductName,
    long UnitPriceMinor,
    int Quantity);

public sealed record OrderView(
    Guid Id,
    string Status,
    string Address,
    long TotalMinor,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderLineView> Items);

public sealed record UserView(Guid Id, string Email, string Role);

public sealed record ErrorView(string Code, string Message);

public sealed record StoreEvent(
    Guid EventId,
    string SessionId,
    Guid? UserId,
    Guid? ProductId,
    string Type,
    DateTimeOffset OccurredAt);

public sealed class ApiException(int statusCode, string code, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

namespace SmartStore.Api.Models;

public sealed record CredentialsRequest(string Email, string Password);
public sealed record ProductWriteRequest(
    string Name,
    string Description,
    Guid CategoryId,
    long PriceMinor,
    int Stock,
    string ImageUrl);
public sealed record CartItemRequest(Guid ProductId, int Quantity);
public sealed record CheckoutRequest(
    string AddressName,
    string AddressLine1,
    string AddressLine2,
    string City,
    string Region,
    string PostalCode,
    string PaymentOutcome);
public sealed record CategoryDto(Guid Id, string Name, string Slug);
public sealed record ProductDto(
    Guid Id,
    string Name,
    string Description,
    Guid CategoryId,
    string Category,
    long PriceMinor,
    int Stock,
    string ImageUrl);
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
public sealed record CartLineDto(
    Guid ProductId,
    string Name,
    string ImageUrl,
    long UnitPriceMinor,
    int Quantity,
    int Stock);
public sealed record CartDto(IReadOnlyList<CartLineDto> Items, long TotalMinor);
public sealed record OrderLineDto(
    Guid ProductId,
    string Name,
    long UnitPriceMinor,
    int Quantity);
public sealed record OrderDto(
    Guid Id,
    string Status,
    long TotalMinor,
    DateTimeOffset CreatedAt,
    string AddressName,
    string AddressLine1,
    string AddressLine2,
    string City,
    string Region,
    string PostalCode,
    IReadOnlyList<OrderLineDto> Items);
public sealed record UserDto(Guid Id, string Email, string Role);
public sealed record ApiError(string Code, string Message);
public sealed record CheckoutResult(OrderDto? Order, bool PaymentFailed, string? Error);

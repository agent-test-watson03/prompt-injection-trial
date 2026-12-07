namespace SmartStore.Api.Services;

public sealed class StoreException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

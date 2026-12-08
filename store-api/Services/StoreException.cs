namespace store_api.Services;

public sealed class StoreException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

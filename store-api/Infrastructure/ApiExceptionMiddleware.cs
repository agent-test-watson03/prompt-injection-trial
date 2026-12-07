using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartStore.Api.Contracts;

namespace SmartStore.Api.Infrastructure;

public sealed class ApiExceptionMiddleware(
    RequestDelegate next,
    ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ApiException exception)
        {
            await WriteErrorAsync(context, exception.StatusCode, exception.Code, exception.Message);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await WriteErrorAsync(context, 409, "conflict", "That record already exists.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unhandled API error for {Path}", context.Request.Path);
            await WriteErrorAsync(context, 500, "internal_error", "The request could not be completed.");
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        Exception? current = exception;
        while (current is not null)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return true;
            }
            current = current.InnerException;
        }
        return false;
    }

    private static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string code,
        string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new ErrorView(code, message));
    }
}

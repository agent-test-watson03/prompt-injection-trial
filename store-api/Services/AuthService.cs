using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;
using SmartStore.Api.Models;

namespace SmartStore.Api.Services;

public sealed class AuthService(
    StoreDbContext database,
    IPasswordHasher<User> passwordHasher,
    IConfiguration configuration,
    ILogger<AuthService> logger)
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);
    private static readonly User DummyUser = new()
    {
        Id = Guid.Empty,
        Email = "invalid@example.invalid",
        NormalizedEmail = "INVALID@EXAMPLE.INVALID",
        PasswordHash = string.Empty,
        Role = "Customer"
    };
    private static readonly string DummyPasswordHash = new PasswordHasher<User>()
        .HashPassword(DummyUser, "not-a-real-password-value");

    public async Task<User> RegisterAsync(HttpContext context, CredentialsRequest request)
    {
        ValidateCredentials(request.Email, request.Password);
        var email = request.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();
        if (await database.Users.AnyAsync(user => user.NormalizedEmail == normalizedEmail))
        {
            throw new StoreException(409, "email_in_use", "An account already uses this email.");
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = normalizedEmail,
            PasswordHash = string.Empty,
            Role = "Customer",
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        database.Users.Add(user);
        try
        {
            await database.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
        {
            logger.LogInformation(exception, "Account registration conflicted with a unique constraint.");
            throw new StoreException(409, "email_in_use", "An account already uses this email.");
        }

        await SignInAsync(context, user);
        logger.LogInformation("Customer account registered: {UserId}", user.Id);
        return user;
    }

    public async Task<User> SignInAsync(HttpContext context, CredentialsRequest request)
    {
        ValidateCredentials(request.Email, request.Password);
        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        var user = await database.Users.SingleOrDefaultAsync(account => account.NormalizedEmail == normalizedEmail);
        var targetUser = user ?? DummyUser;
        var storedHash = user?.PasswordHash ?? DummyPasswordHash;
        var verification = passwordHasher.VerifyHashedPassword(targetUser, storedHash, request.Password);
        if (user is null || verification == PasswordVerificationResult.Failed)
        {
            logger.LogInformation("Sign-in rejected for normalized account identifier {Account}", normalizedEmail);
            throw new StoreException(401, "invalid_credentials", "Invalid email or password.");
        }

        await SignInAsync(context, user);
        logger.LogInformation("Sign-in succeeded for user {UserId}", user.Id);
        return user;
    }

    public async Task<User?> CurrentUserAsync(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue("store_session", out var rawToken) ||
            string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var tokenHash = HashToken(rawToken);
        var session = await database.Sessions.Include(entry => entry.User)
            .SingleOrDefaultAsync(entry => entry.TokenHash == tokenHash && entry.ExpiresAt > DateTimeOffset.UtcNow);
        return session?.User;
    }

    public async Task SignOutAsync(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue("store_session", out var rawToken) &&
            !string.IsNullOrWhiteSpace(rawToken))
        {
            var hash = HashToken(rawToken);
            var session = await database.Sessions.SingleOrDefaultAsync(entry => entry.TokenHash == hash);
            if (session is not null)
            {
                database.Sessions.Remove(session);
                await database.SaveChangesAsync();
            }
        }

        context.Response.Cookies.Delete("store_session", new CookieOptions { Path = "/" });
    }

    public static UserDto ToDto(User user) => new(user.Id, user.Email, user.Role);

    private async Task SignInAsync(HttpContext context, User user)
    {
        var now = DateTimeOffset.UtcNow;
        await database.Sessions.Where(session => session.ExpiresAt <= now)
            .ExecuteDeleteAsync();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        database.Sessions.Add(new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(token),
            ExpiresAt = now.Add(SessionLifetime)
        });
        await database.SaveChangesAsync();
        context.Response.Cookies.Append("store_session", token, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = now.Add(SessionLifetime),
            IsEssential = true
        });
    }

    private static void ValidateCredentials(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 ||
            !System.Net.Mail.MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase))
        {
            throw new StoreException(400, "invalid_email", "Enter a valid email address.");
        }

        if (password is null || password.Length is < 12 or > 128)
        {
            throw new StoreException(400, "invalid_password", "Password must contain 12 to 128 characters.");
        }
    }

    private string HashToken(string token)
    {
        var key = configuration["Store:SessionKey"];
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
        {
            throw new InvalidOperationException("Store:SessionKey must contain at least 32 bytes.");
        }

        return Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(token)));
    }
}

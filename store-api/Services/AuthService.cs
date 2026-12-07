using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SmartStore.Api.Contracts;
using SmartStore.Api.Data;
using SmartStore.Api.Domain;

namespace SmartStore.Api.Services;

public sealed class AuthService(
    StoreDbContext database,
    IPasswordHasher<StoreUser> passwordHasher,
    CartService carts,
    IConfiguration configuration,
    IHostEnvironment hostEnvironment)
{
    private const string SessionCookie = "store_session";
    private static readonly string DummyHash = new PasswordHasher<StoreUser>().HashPassword(
        new StoreUser { Email = "nobody@example.invalid", PasswordHash = "" },
        "never-a-real-password-value");

    public async Task<UserView> RegisterAsync(
        HttpContext context,
        CredentialsRequest request,
        CancellationToken cancellationToken)
    {
        ValidateCredentials(request);
        var email = NormalizeEmail(request.Email);
        if (await database.Users.AnyAsync(user => user.Email == email, cancellationToken))
        {
            throw new ApiException(409, "email_in_use", "An account with this email already exists.");
        }
        var user = new StoreUser { Email = email, PasswordHash = "" };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        database.Users.Add(user);
        await database.SaveChangesAsync(cancellationToken);
        await EstablishSessionAsync(context, user, cancellationToken);
        return new UserView(user.Id, user.Email, user.Role);
    }

    public async Task<UserView> LoginAsync(
        HttpContext context,
        CredentialsRequest request,
        CancellationToken cancellationToken)
    {
        ValidateCredentials(request);
        var email = NormalizeEmail(request.Email);
        var user = await database.Users.FirstOrDefaultAsync(
            candidate => candidate.Email == email, cancellationToken);
        var hash = user?.PasswordHash ?? DummyHash;
        var result = user is null
            ? PasswordVerificationResult.Failed
            : passwordHasher.VerifyHashedPassword(user, hash, request.Password);
        if (result == PasswordVerificationResult.Failed || user is null)
        {
            _ = passwordHasher.VerifyHashedPassword(
                new StoreUser { Email = email, PasswordHash = DummyHash }, DummyHash, request.Password);
            throw new ApiException(401, "invalid_credentials", "Email or password is incorrect.");
        }
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await database.SaveChangesAsync(cancellationToken);
        }
        await EstablishSessionAsync(context, user, cancellationToken);
        return new UserView(user.Id, user.Email, user.Role);
    }

    public void Logout(HttpContext context)
    {
        context.Response.Cookies.Delete(SessionCookie, CookieOptions());
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    public async Task<UserView?> CurrentAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        var userId = CartService.GetUserId(principal);
        if (!userId.HasValue)
        {
            return null;
        }
        var user = await database.Users.AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        return user is null ? null : new UserView(user.Id, user.Email, user.Role);
    }

    private async Task EstablishSessionAsync(
        HttpContext context,
        StoreUser user,
        CancellationToken cancellationToken)
    {
        await carts.MergeGuestCartAsync(context, user.Id, cancellationToken);
        var secret = configuration["Auth:JwtSecret"]
            ?? throw new InvalidOperationException("Auth:JwtSecret is required.");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTimeOffset.UtcNow;
        var token = new JwtSecurityToken(
            issuer: "smart-storefront",
            audience: "smart-storefront-web",
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role)
            ],
            notBefore: now.UtcDateTime,
            expires: now.AddHours(12).UtcDateTime,
            signingCredentials: credentials);
        context.Response.Cookies.Append(SessionCookie,
            new JwtSecurityTokenHandler().WriteToken(token), CookieOptions());
    }

    private CookieOptions CookieOptions()
    {
        var secureSetting = configuration["Auth:CookieSecure"];
        var secure = bool.TryParse(secureSetting, out var configured)
            ? configured
            : !hostEnvironment.IsDevelopment();
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromHours(12),
            Path = "/"
        };
    }

    private static void ValidateCredentials(CredentialsRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrEmpty(request.Password))
        {
            throw new ApiException(400, "invalid_credentials", "Provide an email and password.");
        }
        var validationResults = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        var valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            request,
            new System.ComponentModel.DataAnnotations.ValidationContext(request),
            validationResults,
            validateAllProperties: true);
        if (!valid || request.Password.Any(char.IsControl))
        {
            throw new ApiException(400, "invalid_credentials", "Provide a valid email and password of 12–128 characters.");
        }
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

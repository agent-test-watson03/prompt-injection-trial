using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using store_api.Data;
using store_api.Domain;

namespace store_api.Services;

public sealed class AuthService(AppDbContext database, IPasswordHasher<AppUser> passwordHasher)
{
    public async Task<AppUser> RegisterAsync(string email, string password, string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) ||
            string.IsNullOrWhiteSpace(name))
            throw new StoreException(400, "Email, password, and name are required.");
        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (normalizedEmail.Length is < 3 or > 254 || !normalizedEmail.Contains('@') ||
            password.Length is < 12 or > 128 || name.Trim().Length > 100)
            throw new StoreException(400, "Enter a valid email, a 12–128 character password, and a name.");
        if (await database.Users.AnyAsync(user => user.Email == normalizedEmail, cancellationToken))
            throw new StoreException(409, "An account with this email already exists.");
        var user = new AppUser { Email = normalizedEmail, Name = name.Trim(), Role = "Customer" };
        user.PasswordHash = passwordHasher.HashPassword(user, password);
        database.Users.Add(user);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return user;
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            throw new StoreException(409, "An account with this email already exists.");
        }
    }

    public async Task<AppUser> ValidateLoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            throw new StoreException(401, "Email or password is incorrect.");
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await database.Users.SingleOrDefaultAsync(
            candidate => candidate.Email == normalizedEmail, cancellationToken);
        if (user is null || passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new StoreException(401, "Email or password is incorrect.");
        return user;
    }
}

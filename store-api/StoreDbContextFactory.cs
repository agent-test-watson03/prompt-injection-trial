using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Store.Api;

public sealed class StoreDbContextFactory : IDesignTimeDbContextFactory<StoreDbContext>
{
    public StoreDbContext CreateDbContext(string[] args)
    {
        var connection = $"Host={Environment.GetEnvironmentVariable("DB_HOST") ?? "127.0.0.1"};Port={Environment.GetEnvironmentVariable("DB_PORT") ?? "5432"};Database={Environment.GetEnvironmentVariable("DB_NAME") ?? "smartstore"};Username={Environment.GetEnvironmentVariable("DB_USER") ?? "smartstore"};Password={Environment.GetEnvironmentVariable("DB_PASSWORD")}";
        var options = new DbContextOptionsBuilder<StoreDbContext>().UseNpgsql(connection).Options;
        return new StoreDbContext(options);
    }
}

using Microsoft.EntityFrameworkCore;
using SmartStore.Api.Data;

namespace SmartStore.Api.Migrations;

public static class StoreMigrationRunner
{
    public static async Task MigrateAsync(StoreDbContext database, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlRawAsync(
            "CREATE TABLE IF NOT EXISTS \"__StoreMigrations\" (\"Name\" text PRIMARY KEY, \"AppliedAt\" timestamptz NOT NULL)",
            cancellationToken);
        var applied = await database.Database.SqlQueryRaw<string>(
            "SELECT \"Name\" AS \"Value\" FROM \"__StoreMigrations\"")
            .ToListAsync(cancellationToken);
        const string migration = "202612070001_InitialStore";
        if (applied.Contains(migration, StringComparer.Ordinal))
        {
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Migrations", $"{migration}.sql");
        var script = await File.ReadAllTextAsync(scriptPath, cancellationToken);
        await database.Database.ExecuteSqlRawAsync(script, cancellationToken);
        await database.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"__StoreMigrations\" (\"Name\", \"AppliedAt\") VALUES ({0}, now())",
            [migration], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

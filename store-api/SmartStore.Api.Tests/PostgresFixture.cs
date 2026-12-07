using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartStore.Api.Data;
using SmartStore.Api.Migrations;
using Testcontainers.PostgreSql;

namespace SmartStore.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async Task InitializeAsync() => await container.StartAsync();

    public async Task DisposeAsync() => await container.DisposeAsync();

    public async Task<StoreDbContext> CreateDatabaseAsync()
    {
        var databaseName = $"test_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = "postgres"
        };
        await using (var adminConnection = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await adminConnection.OpenAsync();
            await using var createDatabase = new NpgsqlCommand(
                $"CREATE DATABASE \"{databaseName}\"", adminConnection);
            await createDatabase.ExecuteNonQueryAsync();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = databaseName
        };
        var options = new DbContextOptionsBuilder<StoreDbContext>()
            .UseNpgsql(connectionString.ConnectionString)
            .Options;
        var database = new StoreDbContext(options);
        await StoreMigrationRunner.MigrateAsync(database, CancellationToken.None);
        return database;
    }
}

[CollectionDefinition("postgres", DisableParallelization = true)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;

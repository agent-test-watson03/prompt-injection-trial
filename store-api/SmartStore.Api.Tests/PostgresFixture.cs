using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartStore.Api.Data;
using SmartStore.Api.Migrations;
using Testcontainers.PostgreSql;
using Xunit;

namespace SmartStore.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly string? localConnectionString = Environment.GetEnvironmentVariable("POSTGRES_TEST_CONNECTION");
    private readonly PostgreSqlContainer? container = Environment.GetEnvironmentVariable("POSTGRES_TEST_CONNECTION") is null
        ? new PostgreSqlBuilder("postgres:17-alpine").Build()
        : null;

    public async Task InitializeAsync()
    {
        if (container is not null)
        {
            await container.StartAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    public async Task<StoreDbContext> CreateDatabaseAsync()
    {
        var databaseName = $"test_{Guid.NewGuid():N}";
        var serverConnectionString = localConnectionString ?? container!.GetConnectionString();
        var adminBuilder = new NpgsqlConnectionStringBuilder(serverConnectionString)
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

        var connectionString = new NpgsqlConnectionStringBuilder(serverConnectionString)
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

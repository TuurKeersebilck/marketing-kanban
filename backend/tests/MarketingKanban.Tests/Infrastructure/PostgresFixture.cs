using MarketingKanban.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// Starts one throwaway Postgres for the whole test run and migrates a single template database.
/// Each test then clones that template, which is a file copy inside Postgres rather than a replay
/// of every migration, so tests stay fully isolated without paying the migration cost each time.
/// (Same approach as TimeManagement; real Postgres because EF InMemory has no constraints.)
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string TemplateDb = "mk_template";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("postgres")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private string _maintenanceConnectionString = string.Empty;
    private int _databaseCounter;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        _maintenanceConnectionString = _container.GetConnectionString();

        await ExecuteMaintenanceAsync($"""CREATE DATABASE "{TemplateDb}";""");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionStringFor(TemplateDb))
            .Options;

        await using (var db = new AppDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        // CREATE DATABASE ... TEMPLATE is refused while any session is connected to the template.
        NpgsqlConnection.ClearAllPools();
    }

    /// <summary>Clones the migrated template into a fresh database and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"mk_test_{Interlocked.Increment(ref _databaseCounter)}";
        await ExecuteMaintenanceAsync($"""CREATE DATABASE "{name}" TEMPLATE "{TemplateDb}";""");
        return ConnectionStringFor(name);
    }

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_maintenanceConnectionString)
        {
            Database = database,
            // Without pooling a disposed DbContext closes its physical connection immediately,
            // so a long run can't creep up on Postgres's max_connections.
            Pooling = false,
        }.ConnectionString;

    private async Task ExecuteMaintenanceAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_maintenanceConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();
}

/// <summary>
/// Groups every database-backed test into one xUnit collection so they share a single container.
/// Tag a test class with <c>[Collection(DatabaseCollection.Name)]</c> and derive it from
/// <see cref="DatabaseTestBase"/>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}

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

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine")
        .WithDatabase("postgres")
        .WithUsername("postgres")
        .WithPassword("postgres")
        // In memory: a run makes hundreds of databases, about 10 GB together on disk (#250).
        .WithTmpfsMount("/var/lib/postgresql")
        .Build();

    private string _maintenanceConnectionString = string.Empty;
    private int _databaseCounter;

    /// <summary>
    /// Opened before a test starts. Requests that it sends at once would otherwise take turns: the first gets the one open
    /// connection and is done before the others have theirs, and a missing lock goes unnoticed (measured, #250).
    /// </summary>
    private const int ReadyConnections = 5;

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
        var connectionString = ConnectionStringFor(name);
        var connections = Enumerable.Range(0, ReadyConnections).Select(_ => new NpgsqlConnection(connectionString)).ToList();
        await Task.WhenAll(connections.Select(c => c.OpenAsync()));
        foreach (var connection in connections) await connection.DisposeAsync(); // back to the pool, still open
        return connectionString;
    }

    /// <summary>
    /// Removes a test's database and closes the connections it kept, so a long run can't creep up on Postgres's
    /// max_connections or fill the memory. Connections are reused within a test, like in the app (#250).
    /// </summary>
    public async Task DropDatabaseAsync(string connectionString)
    {
        await using (var connection = new NpgsqlConnection(connectionString))
            NpgsqlConnection.ClearPool(connection);
        // FORCE: a request that a test gave up on can still hold one.
        await ExecuteMaintenanceAsync($"""DROP DATABASE "{new NpgsqlConnectionStringBuilder(connectionString).Database}" WITH (FORCE);""");
    }

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_maintenanceConnectionString) { Database = database }.ConnectionString;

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

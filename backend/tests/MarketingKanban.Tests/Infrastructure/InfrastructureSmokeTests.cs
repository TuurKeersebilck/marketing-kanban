using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>Proves the test infrastructure itself: migrations, isolation, the API over a test database.</summary>
[Collection(DatabaseCollection.Name)]
public class InfrastructureSmokeTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    [Fact]
    public async Task Test_database_has_every_migration_applied()
    {
        var applied = await NewContext().Database.GetAppliedMigrationsAsync();
        var known = Db.Database.GetMigrations();

        Assert.Equal(known, applied);
        Assert.Empty(await NewContext().Database.GetPendingMigrationsAsync());
    }

    // The twins each create the same table. If two tests ever shared a database, the second
    // CREATE TABLE would fail, so both passing proves each test gets its own.
    [Fact]
    public Task Each_test_gets_its_own_database() => CreateProbeTableAsync();

    [Fact]
    public Task Each_test_gets_its_own_database_twin() => CreateProbeTableAsync();

    [Fact]
    public async Task Api_runs_against_the_test_database()
    {
        var response = await CreateClient().GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("Healthy", body!["status"]);
    }

    private async Task CreateProbeTableAsync()
    {
        await Db.Database.ExecuteSqlRawAsync("CREATE TABLE isolation_probe (id int)");
        Assert.Equal(1, await CountProbeTablesAsync());
    }

    private async Task<int> CountProbeTablesAsync() =>
        await NewContext().Database
            .SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_name = 'isolation_probe'")
            .SingleAsync();
}

using MarketingKanban.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// Base for tests that need a real Postgres. xUnit creates a new instance per test method, so
/// every test method gets its own database and can't see another test's rows.
/// </summary>
public abstract class DatabaseTestBase(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly List<AppDbContext> _contexts = [];
    private readonly List<ApiFactory> _factories = [];

    /// <summary>The context used to arrange data. Code under test normally gets its own.</summary>
    protected AppDbContext Db { get; private set; } = null!;

    /// <summary>This test's own database.</summary>
    protected string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        ConnectionString = await fixture.CreateDatabaseAsync();
        Db = NewContext();
    }

    /// <summary>
    /// A second context over the same database. Read results back through one of these: the
    /// arrange context's change tracker would otherwise hand back in-memory entities and hide
    /// code that never actually saved.
    /// </summary>
    protected AppDbContext NewContext()
    {
        var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
        _contexts.Add(context);
        return context;
    }

    /// <summary>The real API over this test's database, for endpoint tests.</summary>
    protected ApiFactory CreateApi() => CreateApi(cs => new ApiFactory(cs));

    /// <summary>A customised API (extra test controllers, test sign-in) over this test's database; disposed with the test.</summary>
    protected TFactory CreateApi<TFactory>(Func<string, TFactory> create) where TFactory : ApiFactory
    {
        var factory = create(ConnectionString);
        _factories.Add(factory);
        return factory;
    }

    /// <summary>An HTTP client for the real API over this test's database.</summary>
    protected HttpClient CreateClient() => CreateApi().CreateClient();

    /// <summary>Removes a deleted thing for good, as a Board Admin does in the Activity tab (#231).</summary>
    protected async Task DeleteForGoodAsync(HttpClient boardAdmin, Guid itemId)
    {
        var deletion = await NewContext().Deletions.SingleAsync(d => d.ItemId == itemId);
        (await boardAdmin.DeleteAsync($"/api/boards/{deletion.BoardId}/deletions/{deletion.Id}")).EnsureSuccessStatusCode();
    }

    public virtual async Task DisposeAsync()
    {
        foreach (var factory in _factories) await factory.DisposeAsync();
        foreach (var context in _contexts) await context.DisposeAsync();
    }
}

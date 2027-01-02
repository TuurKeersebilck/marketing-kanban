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

    /// <summary>Until a request waits for a lock in this database; after a few seconds also when none does, so the test fails on what happened.</summary>
    protected async Task WaitingForLockAsync()
    {
        for (var i = 0; i < 100; i++)
        {
            var waiting = await NewContext().Database.SqlQuery<int>(
                $"""SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'""").SingleAsync();
            if (waiting > 0)
                return;
            await Task.Delay(50);
        }
    }

    /// <summary>Removes a deleted thing for good, as a Board Admin does in the Activity page (#231).</summary>
    protected async Task DeleteForGoodAsync(HttpClient boardAdmin, Guid itemId)
    {
        var deletion = await NewContext().Deletions.SingleAsync(d => d.ItemId == itemId);
        (await boardAdmin.DeleteAsync($"/api/boards/{deletion.BoardId}/deletions/{deletion.Id}")).EnsureSuccessStatusCode();
    }

    /// <summary>
    /// For what may happen at the same moment: holds the board's lock, starts <paramref name="blocked"/>, and runs
    /// <paramref name="meanwhile"/> once that waits for the lock (fails when it never does). Then lets it go on.
    /// </summary>
    protected Task<T> WhileWaitingForBoardAsync<T>(Guid boardId, Func<Task<T>> blocked, Func<AppDbContext, Task> meanwhile) =>
        WhileWaitingAsync(db => db.Boards.Where(b => b.Id == boardId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name)), blocked, meanwhile);

    /// <summary>The same for any lock: <paramref name="takeLock"/> takes the one the request will wait for.</summary>
    protected async Task<T> WhileWaitingAsync<T>(Func<AppDbContext, Task> takeLock, Func<Task<T>> blocked, Func<AppDbContext, Task> meanwhile)
    {
        var db = NewContext();
        await using var tx = await db.Database.BeginTransactionAsync();
        await takeLock(db);
        var running = Task.Run(blocked);
        var locks = NewContext();
        for (var i = 0; await locks.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted").SingleAsync() == 0; i++)
        {
            if (running.IsCompleted || i == 200)
                throw new InvalidOperationException("It didn't wait for the lock.");
            await Task.Delay(25);
        }
        await meanwhile(db);
        await tx.CommitAsync();
        return await running;
    }

    public virtual async Task DisposeAsync()
    {
        try
        {
            foreach (var factory in _factories) await factory.DisposeAsync();
            foreach (var context in _contexts) await context.DisposeAsync();
        }
        finally
        {
            // Without one the database couldn't be made, and that is the error to see.
            if (ConnectionString.Length > 0) await fixture.DropDatabaseAsync(ConnectionString);
        }
    }
}

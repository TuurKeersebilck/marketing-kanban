using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// The real API (Program.cs, middleware, routing) pointed at a given database. Migrations are off:
/// test databases are cloned from an already-migrated template.
/// </summary>
public class ApiFactory(string connectionString, string environment = "Development") : WebApplicationFactory<Program>
{
    /// <summary>For tests that never reach the database (pipeline, routing, the endpoint inventory).</summary>
    public const string UnusedDatabase = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused";

    public ApiFactory() : this(UnusedDatabase) { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        // UseSetting outranks environment variables, so a developer's CONNECTION_STRING (or one
        // from a .env) can never point a test at a real database. Pinned by a test.
        builder.UseSetting("CONNECTION_STRING", connectionString);
        builder.UseSetting("MIGRATE_ON_STARTUP", "false");
        // Tests create their own users; the bootstrap would also query databases that don't exist.
        builder.UseSetting("BOOTSTRAP_ADMIN", "false");
        builder.UseSetting("APP_URL", "https://kanban.example.test");
        // Tests run outbox passes themselves, deterministically.
        builder.UseSetting("EMAIL_WORKER_ENABLED", "false");
    }

    /// <summary>Like the SPA: every request carries the header RequireAjaxHeaderMiddleware asks for.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
    }
}

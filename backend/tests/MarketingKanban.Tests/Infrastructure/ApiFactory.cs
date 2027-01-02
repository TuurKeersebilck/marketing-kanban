using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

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
        // Passwords, also on a machine whose .env has Google sign-in; Google tests set these themselves.
        builder.UseSetting("GOOGLE_CLIENT_ID", "");
        builder.UseSetting("GOOGLE_CLIENT_SECRET", "");
        builder.UseSetting("TRUSTED_PROXY_HOPS", "");
        builder.UseSetting("APP_URL", "https://kanban.example.test");
        // Tests run outbox passes themselves, deterministically.
        builder.UseSetting("EMAIL_WORKER_ENABLED", "false");
        builder.UseSetting("NOTIFICATION_WORKER_ENABLED", "false");
        builder.UseSetting("RECURRING_WORKER_ENABLED", "false");
        builder.UseSetting("REMINDER_WORKER_ENABLED", "false");
        builder.UseSetting("AUTO_ARCHIVE_WORKER_ENABLED", "false");
        builder.UseSetting("INBOX_CLEANUP_WORKER_ENABLED", "false");
        builder.UseSetting("DELETED_CLEANUP_WORKER_ENABLED", "false");
        builder.UseSetting("ATTACHMENT_SWEEP_ENABLED", "false");
        builder.UseSetting("ATTACHMENTS_PATH", AttachmentsPath);
        if (FastPasswords)
            builder.ConfigureServices(services => services.Configure<PasswordHasherOptions>(o => o.IterationCount = TestUsers.HashIterations));
    }

    /// <summary>Passwords are slow to hash on purpose, which a test only pays for (#250). PasswordHashingTests looks at the real strength.</summary>
    protected virtual bool FastPasswords => true;

    /// <summary>A directory of this factory's own, so tests can look at the files and never share them.</summary>
    public string AttachmentsPath { get; } = Path.Combine(Path.GetTempPath(), "mk-test-attachments", Guid.NewGuid().ToString("N"));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(AttachmentsPath))
            Directory.Delete(AttachmentsPath, recursive: true);
    }

    /// <summary>Like the SPA: every request carries the header RequireAjaxHeaderMiddleware asks for.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
    }
}

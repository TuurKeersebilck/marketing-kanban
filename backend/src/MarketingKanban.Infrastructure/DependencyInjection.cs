using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Infrastructure.Email;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Infrastructure.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Keys that encrypt the auth cookie live in the database: a redeploy keeps everyone signed in.
        services.AddDataProtection()
            .SetApplicationName("MarketingKanban")
            .PersistKeysToDbContext<AppDbContext>();

        services.AddSingleton(SmtpOptions.FromConfiguration(configuration));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<IDescriptionSanitizer, DescriptionSanitizer>();
        // Off in tests (they run passes themselves) and anywhere a second instance must not send.
        if (configuration.GetValue("EMAIL_WORKER_ENABLED", true))
            services.AddHostedService<EmailOutboxWorker>();

        services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("database");

        return services;
    }
}

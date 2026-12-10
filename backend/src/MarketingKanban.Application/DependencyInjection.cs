using MarketingKanban.Application.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Application;

public static class DependencyInjection
{
    /// <summary>Registers application services. Each feature adds its services here.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // One instance per request behind both interfaces, so the audit sees the checks the services made.
        services.AddScoped<AccessService>();
        services.AddScoped<IAccessService>(sp => sp.GetRequiredService<AccessService>());
        services.AddScoped<IPermissionAudit>(sp => sp.GetRequiredService<AccessService>());
        return services;
    }
}

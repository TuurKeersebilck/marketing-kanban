using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Application;

public static class DependencyInjection
{
    /// <summary>Registers application services. Each feature adds its services here.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services) => services;
}

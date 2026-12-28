using GameStore.App.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GameStore.App;

public static class Installer
{
    public static IServiceCollection AddGameStoreApplication(this IServiceCollection services)
    {
        services.AddSingleton<ProviderA>();
        services.AddSingleton<ProviderB>();
        services.AddSingleton<ProviderService>();
        services.AddScoped<OrderService>();
        return services;
    }
}
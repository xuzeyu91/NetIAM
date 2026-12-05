using Microsoft.Extensions.DependencyInjection;
using NetIAM.Connectors;
using NetIAM.Integrations.Abstractions;
using NetIAM.Integrations.Providers;
using NetIAM.Integrations.Services;

namespace NetIAM.Integrations.Extensions;

public static class IntegrationServiceCollectionExtensions
{
    public static IServiceCollection AddNetIamIntegrations(this IServiceCollection services)
    {
        // The provider implementations and their HTTP governance live in the reusable
        // NetIAM.Connectors package; this layer only adapts them to the platform contracts.
        services.AddNetIamConnectors();

        services.AddScoped<DingTalkAuthProviderHandler>();
        services.AddScoped<FeishuAuthProviderHandler>();
        services.AddScoped<WeComAuthProviderHandler>();
        services.AddScoped<DingTalkDirectorySyncProvider>();
        services.AddScoped<FeishuDirectorySyncProvider>();
        services.AddScoped<WeComDirectorySyncProvider>();


        services.AddScoped<IExternalAuthProviderHandler>(sp => sp.GetRequiredService<DingTalkAuthProviderHandler>());
        services.AddScoped<IExternalAuthProviderHandler>(sp => sp.GetRequiredService<FeishuAuthProviderHandler>());
        services.AddScoped<IExternalAuthProviderHandler>(sp => sp.GetRequiredService<WeComAuthProviderHandler>());
        services.AddScoped<IExternalAuthProviderFactory, ExternalAuthProviderFactory>();

        services.AddScoped<IDirectorySyncProvider>(sp => sp.GetRequiredService<DingTalkDirectorySyncProvider>());
        services.AddScoped<IDirectorySyncProvider>(sp => sp.GetRequiredService<FeishuDirectorySyncProvider>());
        services.AddScoped<IDirectorySyncProvider>(sp => sp.GetRequiredService<WeComDirectorySyncProvider>());
        services.AddScoped<IDirectorySyncProviderFactory, DirectorySyncProviderFactory>();

        return services;
    }
}

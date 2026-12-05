using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Providers;
using NetIAM.Connectors.Services;

namespace NetIAM.Connectors;

/// <summary>DI registration for the built-in IAM connectors and factories.</summary>
public static class ConnectorServiceCollectionExtensions
{
    public static IServiceCollection AddNetIamConnectors(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<IAuthCodeStore, InMemoryAuthCodeStore>();
        services.TryAddSingleton<IAuthCodeDelivery, LoggingAuthCodeDelivery>();

        services.AddHttpClient<DingTalkAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<FeishuAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<WeComAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<DingTalkDirectorySyncConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<FeishuDirectorySyncConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<WeComDirectorySyncConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<GitHubAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<GiteeAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<QQAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<WeChatAuthConnector>(ConfigureProviderHttpClient);
        services.AddHttpClient<AlipayAuthConnector>(ConfigureProviderHttpClient);
        services.AddScoped<MailAuthConnector>();
        services.AddScoped<SmsAuthConnector>();

        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<DingTalkAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<FeishuAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<WeComAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<GitHubAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<GiteeAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<QQAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<WeChatAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<AlipayAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<MailAuthConnector>());
        services.AddScoped<IExternalAuthConnector>(sp => sp.GetRequiredService<SmsAuthConnector>());
        services.AddScoped<ICodeAuthConnector>(sp => sp.GetRequiredService<MailAuthConnector>());
        services.AddScoped<ICodeAuthConnector>(sp => sp.GetRequiredService<SmsAuthConnector>());
        services.AddScoped<IExternalAuthConnectorFactory, ExternalAuthConnectorFactory>();

        services.AddScoped<IDirectorySyncConnector>(sp => sp.GetRequiredService<DingTalkDirectorySyncConnector>());
        services.AddScoped<IDirectorySyncConnector>(sp => sp.GetRequiredService<FeishuDirectorySyncConnector>());
        services.AddScoped<IDirectorySyncConnector>(sp => sp.GetRequiredService<WeComDirectorySyncConnector>());
        services.AddScoped<IDirectorySyncConnectorFactory, DirectorySyncConnectorFactory>();

        return services;
    }

    private static void ConfigureProviderHttpClient(IServiceProvider _, HttpClient httpClient)
    {
        httpClient.Timeout = TimeSpan.FromSeconds(30);
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("NetIAM-Connectors/1.0");
    }
}

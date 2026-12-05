using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Models;

namespace NetIAM.Connectors.Abstractions;

/// <summary>External identity provider kinds supported by the built-in connectors.</summary>
public enum ConnectorProviderType
{
    DingTalk = 1,
    Feishu = 2,
    WeCom = 3,
    Alipay = 4,
    Gitee = 5,
    GitHub = 6,
    Mail = 7,
    QQ = 8,
    Sms = 9,
    WeChat = 10
}

/// <summary>External SSO connector contract.</summary>
public interface IExternalAuthConnector
{
    ConnectorProviderType ProviderType { get; }

    Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default);

    Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default);

    Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default);
}

/// <summary>Resolves an external SSO connector by provider kind.</summary>
public interface IExternalAuthConnectorFactory
{
    IExternalAuthConnector Resolve(ConnectorProviderType providerType);
}

/// <summary>Directory synchronization connector contract.</summary>
public interface IDirectorySyncConnector
{
    ConnectorProviderType ProviderType { get; }

    Task<IReadOnlyCollection<DirectoryOrganizationSnapshot>> PullOrganizationsAsync(
        IdentitySourceSettings identitySource,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<DirectoryUserSnapshot>> PullUsersAsync(
        IdentitySourceSettings identitySource,
        CancellationToken cancellationToken = default);

    Task<DirectoryNormalizedEvent?> NormalizeWebhookAsync(
        IdentitySourceSettings identitySource,
        string payload,
        CancellationToken cancellationToken = default);
}

/// <summary>Resolves a directory synchronization connector by provider kind.</summary>
public interface IDirectorySyncConnectorFactory
{
    IDirectorySyncConnector Resolve(ConnectorProviderType providerType);
}

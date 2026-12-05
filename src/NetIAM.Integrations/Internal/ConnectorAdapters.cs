using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using ConnectorModels = NetIAM.Connectors.Models;
using DomainContracts = NetIAM.Domain.Contracts;

namespace NetIAM.Integrations.Internal;

/// <summary>
/// Translates between the platform domain types and the provider-agnostic
/// NetIAM.Connectors package types.
/// </summary>
internal static class ConnectorAdapters
{
    public static IdentityProviderSettings ToSettings(IdentityProviderEntity provider)
        => new(provider.Code, provider.ConfigJson);

    public static IdentitySourceSettings ToSettings(IdentitySourceEntity source)
        => new(source.Code, source.BasicConfigJson);

    public static ConnectorProviderType ToConnector(ExternalProviderType providerType)
        => providerType switch
        {
            ExternalProviderType.DingTalk => ConnectorProviderType.DingTalk,
            ExternalProviderType.Feishu => ConnectorProviderType.Feishu,
            ExternalProviderType.WeCom => ConnectorProviderType.WeCom,
            ExternalProviderType.Alipay => ConnectorProviderType.Alipay,
            ExternalProviderType.Gitee => ConnectorProviderType.Gitee,
            ExternalProviderType.GitHub => ConnectorProviderType.GitHub,
            ExternalProviderType.Mail => ConnectorProviderType.Mail,
            ExternalProviderType.QQ => ConnectorProviderType.QQ,
            ExternalProviderType.Sms => ConnectorProviderType.Sms,
            ExternalProviderType.WeChat => ConnectorProviderType.WeChat,
            _ => throw new InvalidOperationException($"Unsupported provider type: {providerType}.")
        };

    public static ConnectorProviderType ToConnector(IdentitySourceProviderType providerType)
        => providerType switch
        {
            IdentitySourceProviderType.DingTalk => ConnectorProviderType.DingTalk,
            IdentitySourceProviderType.Feishu => ConnectorProviderType.Feishu,
            IdentitySourceProviderType.WeCom => ConnectorProviderType.WeCom,
            _ => throw new InvalidOperationException($"Unsupported identity source provider type: {providerType}.")
        };

    public static ConnectorModels.ExternalAuthRequest ToConnector(DomainContracts.ExternalAuthRequest request)
        => new(
            request.TenantId,
            request.ProviderCode,
            request.CallbackBaseUri,
            request.State,
            request.LoginHint);

    public static ConnectorModels.ExternalAuthCallback ToConnector(DomainContracts.ExternalAuthCallback callback)
        => new(
            callback.TenantId,
            callback.ProviderCode,
            callback.AuthorizationCode,
            callback.State,
            callback.RedirectUri,
            callback.LoginHint);

    public static DomainContracts.ExternalUserAccessToken ToDomain(ConnectorModels.ExternalUserAccessToken token)
        => new(token.AccessToken, token.ExpiresAt);

    public static DomainContracts.ExternalUserProfile ToDomain(ConnectorModels.ExternalUserProfile profile)
        => new(
            profile.OpenId,
            profile.UnionId,
            profile.Name,
            profile.Email,
            profile.Mobile,
            profile.AvatarUrl,
            profile.RawProfileJson);

    public static DomainContracts.DirectoryOrganizationSnapshot ToDomain(ConnectorModels.DirectoryOrganizationSnapshot snapshot)
        => new(snapshot.ExternalId, snapshot.Name, snapshot.ParentExternalId);

    public static DomainContracts.DirectoryUserSnapshot ToDomain(ConnectorModels.DirectoryUserSnapshot snapshot)
        => new(
            snapshot.ExternalId,
            snapshot.Username,
            snapshot.DisplayName,
            snapshot.Email,
            snapshot.Mobile,
            snapshot.DepartmentExternalId);

    public static DomainContracts.DirectoryNormalizedEvent ToDomain(ConnectorModels.DirectoryNormalizedEvent result)
        => new(result.EventType, result.ExternalId, result.PayloadJson);
}

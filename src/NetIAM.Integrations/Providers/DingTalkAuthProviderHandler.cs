using NetIAM.Connectors.Abstractions;
using NetIAM.Domain.Contracts;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Integrations.Abstractions;
using NetIAM.Integrations.Internal;

namespace NetIAM.Integrations.Providers;

/// <summary>Platform adapter over the reusable DingTalk connector from NetIAM.Connectors.</summary>
public sealed class DingTalkAuthProviderHandler(IExternalAuthConnectorFactory connectorFactory) : IExternalAuthProviderHandler
{
    private IExternalAuthConnector Connector => connectorFactory.Resolve(ConnectorProviderType.DingTalk);

    public ExternalProviderType ProviderType => ExternalProviderType.DingTalk;

    public async Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderEntity provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
        => await Connector.BuildAuthorizeUrlAsync(
            ConnectorAdapters.ToSettings(provider),
            ConnectorAdapters.ToConnector(request),
            cancellationToken);

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderEntity provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
        => ConnectorAdapters.ToDomain(await Connector.ExchangeTokenAsync(
            ConnectorAdapters.ToSettings(provider),
            ConnectorAdapters.ToConnector(callback),
            cancellationToken));

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderEntity provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
        => ConnectorAdapters.ToDomain(await Connector.GetUserProfileAsync(
            ConnectorAdapters.ToSettings(provider),
            new Connectors.Models.ExternalUserAccessToken(accessToken.AccessToken, accessToken.ExpiresAt),
            cancellationToken));
}

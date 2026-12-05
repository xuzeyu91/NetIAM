using NetIAM.Connectors.Abstractions;
using NetIAM.Domain.Contracts;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Integrations.Abstractions;
using NetIAM.Integrations.Internal;

namespace NetIAM.Integrations.Providers;

/// <summary>Platform adapter over the reusable DingTalk directory connector.</summary>
public sealed class DingTalkDirectorySyncProvider(IDirectorySyncConnectorFactory connectorFactory) : IDirectorySyncProvider
{
    private IDirectorySyncConnector Connector => connectorFactory.Resolve(ConnectorProviderType.DingTalk);

    public IdentitySourceProviderType ProviderType => IdentitySourceProviderType.DingTalk;

    public async Task<IReadOnlyCollection<DirectoryOrganizationSnapshot>> PullOrganizationsAsync(
        IdentitySourceEntity identitySource,
        CancellationToken cancellationToken = default)
        => (await Connector.PullOrganizationsAsync(ConnectorAdapters.ToSettings(identitySource), cancellationToken))
            .Select(ConnectorAdapters.ToDomain)
            .ToArray();

    public async Task<IReadOnlyCollection<DirectoryUserSnapshot>> PullUsersAsync(
        IdentitySourceEntity identitySource,
        CancellationToken cancellationToken = default)
        => (await Connector.PullUsersAsync(ConnectorAdapters.ToSettings(identitySource), cancellationToken))
            .Select(ConnectorAdapters.ToDomain)
            .ToArray();

    public async Task<DirectoryNormalizedEvent?> NormalizeWebhookAsync(
        IdentitySourceEntity identitySource,
        string payload,
        CancellationToken cancellationToken = default)
    {
        var result = await Connector.NormalizeWebhookAsync(
            ConnectorAdapters.ToSettings(identitySource),
            payload,
            cancellationToken);
        return result is null ? null : ConnectorAdapters.ToDomain(result);
    }
}

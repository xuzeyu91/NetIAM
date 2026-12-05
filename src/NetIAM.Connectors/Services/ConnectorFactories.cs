using NetIAM.Connectors.Abstractions;

namespace NetIAM.Connectors.Services;

/// <summary>Default registry-backed external auth connector factory.</summary>
public sealed class ExternalAuthConnectorFactory(IEnumerable<IExternalAuthConnector> connectors) : IExternalAuthConnectorFactory
{
    private readonly IReadOnlyDictionary<ConnectorProviderType, IExternalAuthConnector> _connectors =
        connectors.ToDictionary(x => x.ProviderType);

    public IExternalAuthConnector Resolve(ConnectorProviderType providerType)
    {
        if (_connectors.TryGetValue(providerType, out var connector))
        {
            return connector;
        }

        throw new InvalidOperationException($"External auth connector not registered: {providerType}.");
    }
}

/// <summary>Default registry-backed directory sync connector factory.</summary>
public sealed class DirectorySyncConnectorFactory(IEnumerable<IDirectorySyncConnector> connectors) : IDirectorySyncConnectorFactory
{
    private readonly IReadOnlyDictionary<ConnectorProviderType, IDirectorySyncConnector> _connectors =
        connectors.ToDictionary(x => x.ProviderType);

    public IDirectorySyncConnector Resolve(ConnectorProviderType providerType)
    {
        if (_connectors.TryGetValue(providerType, out var connector))
        {
            return connector;
        }

        throw new InvalidOperationException($"Directory sync connector not registered: {providerType}.");
    }
}

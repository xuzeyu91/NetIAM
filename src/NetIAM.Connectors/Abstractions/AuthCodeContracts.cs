using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NetIAM.Connectors.Abstractions;

public enum AuthCodeChannel
{
    Mail = 1,
    Sms = 2
}

public sealed record AuthCodeConsumption(string Destination);

/// <summary>Stores one-time mail/SMS codes. Codes are stored hashed, never in plain text.</summary>
public interface IAuthCodeStore
{
    Task IssueAsync(
        string tenantId,
        string destination,
        string code,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default);

    Task<AuthCodeConsumption?> ConsumeAsync(
        string tenantId,
        string code,
        CancellationToken cancellationToken = default);
}

/// <summary>Delivers an issued code through the host's mail or SMS gateway.</summary>
public interface IAuthCodeDelivery
{
    Task SendAsync(
        AuthCodeChannel channel,
        string destination,
        string code,
        CancellationToken cancellationToken = default);
}

/// <summary>Additional contract implemented by code-based (mail/SMS) connectors.</summary>
public interface ICodeAuthConnector : IExternalAuthConnector
{
    AuthCodeChannel Channel { get; }

    Task SendCodeAsync(
        Configuration.IdentityProviderSettings provider,
        string destination,
        CancellationToken cancellationToken = default);
}

public sealed class InMemoryAuthCodeStore : IAuthCodeStore
{
    private sealed record Entry(string Destination, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Entry>> _codes = new(StringComparer.OrdinalIgnoreCase);

    public Task IssueAsync(
        string tenantId,
        string destination,
        string code,
        TimeSpan lifetime,
        CancellationToken cancellationToken = default)
    {
        var codes = _codes.GetOrAdd(tenantId, _ => new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal));
        codes[Hash(code)] = new Entry(destination, DateTimeOffset.UtcNow.Add(lifetime));
        return Task.CompletedTask;
    }

    public Task<AuthCodeConsumption?> ConsumeAsync(
        string tenantId,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (!_codes.TryGetValue(tenantId, out var codes)
            || !codes.TryRemove(Hash(code), out var entry)
            || entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return Task.FromResult<AuthCodeConsumption?>(null);
        }

        return Task.FromResult<AuthCodeConsumption?>(new AuthCodeConsumption(entry.Destination));
    }

    private static string Hash(string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))).ToLowerInvariant();
}

/// <summary>
/// Default delivery implementation. Hosts should replace it with an SMTP or SMS gateway;
/// the development portal can expose codes directly instead.
/// </summary>
public sealed class LoggingAuthCodeDelivery(ILogger<LoggingAuthCodeDelivery> logger) : IAuthCodeDelivery
{
    public Task SendAsync(
        AuthCodeChannel channel,
        string destination,
        string code,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Auth code issued via {Channel} for {Destination}.", channel, destination);
        return Task.CompletedTask;
    }
}

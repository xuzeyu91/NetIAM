using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace NetIAM.OpenApi;

public interface IOpenApiClientStore
{
    OpenApiClientOptions? Find(string clientId);
}

public sealed class ConfigurationOpenApiClientStore(IOptions<OpenApiOptions> options) : IOpenApiClientStore
{
    public OpenApiClientOptions? Find(string clientId)
        => options.Value.Clients.FirstOrDefault(x =>
            string.Equals(x.ClientId, clientId, StringComparison.OrdinalIgnoreCase));
}

public interface IOpenApiTokenService
{
    Task<(string Code, string? Token)> IssueAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken = default);

    Task<OpenApiPrincipal?> ValidateAsync(string token, CancellationToken cancellationToken = default);

    Task RevokeAsync(string clientId, CancellationToken cancellationToken = default);
}

public sealed record OpenApiTokenEntry(
    string ClientId,
    string TenantId,
    string[] Scopes,
    DateTimeOffset ExpiresAt);

/// <summary>
/// Issues and validates private OpenAPI access tokens. Tokens are kept in a distributed cache
/// following eIAM's Redis-backed access token store, with one active token per client.
/// </summary>
public sealed class OpenApiTokenService(
    IDistributedCache cache,
    IOptions<OpenApiOptions> options,
    IOpenApiClientStore clientStore) : IOpenApiTokenService
{
    private const string TokenKeyPrefix = "openapi:access_token:";
    private const string IndexKeyPrefix = "openapi:index:";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<(string Code, string? Token)> IssueAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken = default)
    {
        var client = clientStore.Find(clientId);
        if (client is null || !OpenApiSecretHasher.Matches(clientSecret, client.ClientSecretHash))
        {
            return (OpenApiStatus.InvalidClient, null);
        }

        if (!client.Enabled)
        {
            return (OpenApiStatus.ClientUnauthorized, null);
        }

        var existingToken = await cache.GetStringAsync(IndexKeyPrefix + client.ClientId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(existingToken))
        {
            var existingEntry = await ReadEntryAsync(existingToken, cancellationToken);
            if (existingEntry is not null && existingEntry.ExpiresAt > DateTimeOffset.UtcNow)
            {
                return (OpenApiStatus.Success, existingToken);
            }
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(72))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var entry = new OpenApiTokenEntry(
            client.ClientId,
            client.TenantId,
            client.Scopes.ToArray(),
            DateTimeOffset.UtcNow.AddSeconds(options.Value.TokenExpiresInSeconds));

        await SaveAsync(token, entry, cancellationToken);
        return (OpenApiStatus.Success, token);
    }

    public async Task<OpenApiPrincipal?> ValidateAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var entry = await ReadEntryAsync(token, cancellationToken);
        if (entry is null || entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }

        var index = await cache.GetStringAsync(IndexKeyPrefix + entry.ClientId, cancellationToken);
        if (!string.Equals(index, token, StringComparison.Ordinal))
        {
            return null;
        }

        return new OpenApiPrincipal(entry.ClientId, entry.TenantId, entry.Scopes);
    }

    public async Task RevokeAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var token = await cache.GetStringAsync(IndexKeyPrefix + clientId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(token))
        {
            await cache.RemoveAsync(TokenKeyPrefix + token, cancellationToken);
        }

        await cache.RemoveAsync(IndexKeyPrefix + clientId, cancellationToken);
    }

    private async Task<OpenApiTokenEntry?> ReadEntryAsync(string token, CancellationToken cancellationToken)
    {
        var json = await cache.GetStringAsync(TokenKeyPrefix + token, cancellationToken);
        return string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<OpenApiTokenEntry>(json, JsonOptions);
    }

    private async Task SaveAsync(string token, OpenApiTokenEntry entry, CancellationToken cancellationToken)
    {
        var expiration = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(
                Math.Max(60, options.Value.TokenExpiresInSeconds))
        };

        await cache.SetStringAsync(
            TokenKeyPrefix + token,
            JsonSerializer.Serialize(entry, JsonOptions),
            expiration,
            cancellationToken);
        await cache.SetStringAsync(
            IndexKeyPrefix + entry.ClientId,
            token,
            expiration,
            cancellationToken);
    }
}

/// <summary>Authenticates private OpenAPI calls via eIAM's token header (or a Bearer token).</summary>
public sealed class OpenApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOpenApiTokenService tokenService)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "OpenApiToken";
    public const string TokenHeader = "x-topiam-access-token";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ResolveToken();
        if (string.IsNullOrWhiteSpace(token))
        {
            return AuthenticateResult.NoResult();
        }

        var principal = await tokenService.ValidateAsync(token, Context.RequestAborted);
        if (principal is null)
        {
            return AuthenticateResult.Fail("Invalid access token.");
        }

        var identity = new ClaimsIdentity(SchemeName);
        identity.AddClaim(new Claim("client_id", principal.ClientId));
        identity.AddClaim(new Claim("tenant_id", principal.TenantId));
        foreach (var scope in principal.Scopes)
        {
            identity.AddClaim(new Claim("scope", scope));
        }

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    private string? ResolveToken()
    {
        if (Request.Headers.TryGetValue(TokenHeader, out var headerValues))
        {
            var value = headerValues.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        var authorization = Request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? authorization["Bearer ".Length..].Trim()
            : null;
    }
}

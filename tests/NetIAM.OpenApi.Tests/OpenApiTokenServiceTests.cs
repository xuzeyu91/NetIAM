using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NetIAM.OpenApi;

namespace NetIAM.OpenApi.Tests;

public sealed class OpenApiSecretHasherTests
{
    [Fact]
    public void ComputeHex_MatchesKnownSha256()
    {
        Assert.Equal(
            "7b815b781c3f2f4610a9aa8fbc39ca664e0f5d83892953f3780d4904a226951f",
            OpenApiSecretHasher.ComputeHex("NetIAM.OpenApi#2026"));
    }

    [Fact]
    public void Matches_RejectsWrongOrUnconfiguredSecret()
    {
        var hash = OpenApiSecretHasher.ComputeHex("correct-secret");

        Assert.True(OpenApiSecretHasher.Matches("correct-secret", hash));
        Assert.False(OpenApiSecretHasher.Matches("wrong-secret", hash));
        Assert.False(OpenApiSecretHasher.Matches("correct-secret", ""));
    }
}

public sealed class OpenApiTokenServiceTests
{
    private const string Secret = "client-secret";

    private static OpenApiTokenService CreateService(
        OpenApiClientOptions? client = null,
        IDistributedCache? cache = null)
    {
        List<OpenApiClientOptions> clients = client is null ? [] : [client];
        var options = Options.Create(new OpenApiOptions
        {
            TokenExpiresInSeconds = 7200,
            Clients = clients
        });

        return new OpenApiTokenService(
            cache ?? new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            options,
            new ConfigurationOpenApiClientStore(options));
    }

    private static OpenApiClientOptions ValidClient(bool enabled = true) => new()
    {
        TenantId = "tenant-default",
        ClientId = "erp-client",
        ClientSecretHash = OpenApiSecretHasher.ComputeHex(Secret),
        Enabled = enabled,
        Scopes = [OpenApiScopes.UserRead, OpenApiScopes.OrganizationRead]
    };

    [Fact]
    public async Task Issue_WithWrongCredentials_ReturnsInvalidClient()
    {
        var service = CreateService(ValidClient());

        var result = await service.IssueAsync("erp-client", "wrong-secret");

        Assert.Equal(OpenApiStatus.InvalidClient, result.Code);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task Issue_WithUnknownClient_ReturnsInvalidClient()
    {
        var service = CreateService(ValidClient());

        var result = await service.IssueAsync("unknown-client", Secret);

        Assert.Equal(OpenApiStatus.InvalidClient, result.Code);
    }

    [Fact]
    public async Task Issue_WithDisabledClient_ReturnsClientUnauthorized()
    {
        var service = CreateService(ValidClient(enabled: false));

        var result = await service.IssueAsync("erp-client", Secret);

        Assert.Equal(OpenApiStatus.ClientUnauthorized, result.Code);
    }

    [Fact]
    public async Task Issue_ValidCredentials_ReturnsTokenWithTenantAndScopes()
    {
        var service = CreateService(ValidClient());

        var issued = await service.IssueAsync("erp-client", Secret);
        Assert.Equal(OpenApiStatus.Success, issued.Code);
        Assert.False(string.IsNullOrWhiteSpace(issued.Token));

        var principal = await service.ValidateAsync(issued.Token!);

        Assert.NotNull(principal);
        Assert.Equal("erp-client", principal.ClientId);
        Assert.Equal("tenant-default", principal.TenantId);
        Assert.Contains(OpenApiScopes.UserRead, principal.Scopes);
        Assert.Contains(OpenApiScopes.OrganizationRead, principal.Scopes);
        Assert.DoesNotContain(OpenApiScopes.UserWrite, principal.Scopes);
    }

    [Fact]
    public async Task Issue_CalledTwice_ReusesActiveToken()
    {
        var service = CreateService(ValidClient());

        var first = await service.IssueAsync("erp-client", Secret);
        var second = await service.IssueAsync("erp-client", Secret);

        Assert.Equal(first.Token, second.Token);
    }

    [Fact]
    public async Task Validate_WithUnknownToken_ReturnsNull()
    {
        var service = CreateService(ValidClient());

        Assert.Null(await service.ValidateAsync("not-a-token"));
    }

    [Fact]
    public async Task Revoke_InvalidatesToken()
    {
        var service = CreateService(ValidClient());
        var issued = await service.IssueAsync("erp-client", Secret);

        await service.RevokeAsync("erp-client");

        Assert.Null(await service.ValidateAsync(issued.Token!));
    }

    [Fact]
    public async Task Issue_AfterRevoke_CreatesDifferentToken()
    {
        var service = CreateService(ValidClient());
        var first = await service.IssueAsync("erp-client", Secret);

        await service.RevokeAsync("erp-client");
        var second = await service.IssueAsync("erp-client", Secret);

        Assert.NotEqual(first.Token, second.Token);
    }
}

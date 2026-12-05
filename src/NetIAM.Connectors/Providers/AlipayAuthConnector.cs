using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Internal;
using NetIAM.Connectors.Models;

namespace NetIAM.Connectors.Providers;

/// <summary>Alipay OAuth2 connector using the RSA2 signed gateway API.</summary>
public sealed class AlipayAuthConnector(HttpClient httpClient) : IExternalAuthConnector
{
    private const string DefaultGateway = "https://openapi.alipay.com/gateway.do";
    private static readonly JsonSerializerOptions PayloadOptions = new(JsonSerializerDefaults.Web);

    public ConnectorProviderType ProviderType => ConnectorProviderType.Alipay;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var redirectUri = UrlEncoder.Default.Encode($"{request.CallbackBaseUri.TrimEnd('/')}/login/alipay/{provider.Code}");
        var state = UrlEncoder.Default.Encode(request.State);
        var scope = UrlEncoder.Default.Encode(ConnectorConfig.OptionalString(config, "scope", "auth_user"));
        return Task.FromResult(
            $"https://openauth.alipay.com/oauth2/publicAppAuthorize.htm?app_id={appId}&scope={scope}&redirect_uri={redirectUri}&state={state}");
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var response = await CallGatewayAsync(
            provider,
            "alipay.system.oauth.token",
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = callback.AuthorizationCode
            },
            cancellationToken);
        using (response)
        {
            response.EnsureSuccessStatusCode();
            var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).RootElement;
            var result = GetResult(root, "alipay_system_oauth_token_response");
            var token = result.TryGetProperty("access_token", out var tokenNode) ? tokenNode.GetString() : null;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("Alipay access_token missing.");
            }

            var expiresIn = result.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var parsed)
                ? parsed
                : 3600;
            var userId = result.TryGetProperty("user_id", out var userIdNode) ? userIdNode.GetString() : string.Empty;
            var payload = JsonSerializer.Serialize(new { token, userId });
            return new ExternalUserAccessToken(
                Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)),
                DateTimeOffset.UtcNow.AddSeconds(expiresIn));
        }
    }

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Deserialize<AlipayTokenPayload>(
            Encoding.UTF8.GetString(Convert.FromBase64String(accessToken.AccessToken)),
            PayloadOptions)
            ?? throw new InvalidOperationException("Invalid Alipay token payload.");

        using var response = await CallGatewayAsync(
            provider,
            "alipay.user.info.share",
            new Dictionary<string, string> { ["auth_token"] = payload.Token },
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var root = JsonDocument.Parse(rawJson).RootElement;
        var result = GetResult(root, "alipay_user_info_share_response");
        var openId = result.TryGetProperty("user_id", out var userId) ? userId.GetString() : payload.UserId;
        if (string.IsNullOrWhiteSpace(openId))
        {
            throw new InvalidOperationException("Alipay user profile missing user_id.");
        }

        return new ExternalUserProfile(
            openId,
            null,
            result.TryGetProperty("nick_name", out var nick) ? nick.GetString() : null,
            result.TryGetProperty("email", out var email) ? email.GetString() : null,
            result.TryGetProperty("mobile", out var mobile) ? mobile.GetString() : null,
            result.TryGetProperty("avatar", out var avatar) ? avatar.GetString() : null,
            rawJson);
    }

    private sealed record AlipayTokenPayload(string Token, string UserId);

    private async Task<HttpResponseMessage> CallGatewayAsync(
        IdentityProviderSettings provider,
        string method,
        IReadOnlyDictionary<string, string> businessParameters,
        CancellationToken cancellationToken)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var privateKey = ConnectorConfig.RequiredStringAny(config, "privateKeyPem", "privateKey", "appPrivateKey");
        var gateway = ConnectorConfig.OptionalString(config, "gatewayUrl", DefaultGateway);

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["app_id"] = appId,
            ["charset"] = "utf-8",
            ["format"] = "JSON",
            ["method"] = method,
            ["sign_type"] = "RSA2",
            ["timestamp"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss")
        };
        foreach (var parameter in businessParameters)
        {
            parameters[parameter.Key] = parameter.Value;
        }

        parameters["sign"] = Sign(parameters, privateKey);
        return await httpClient.PostJsonAsyncWithGovernance("alipay-auth", gateway, parameters, cancellationToken);
    }

    public static string Sign(IReadOnlyDictionary<string, string> parameters, string privateKeyPem)
    {
        var canonical = string.Join('&', parameters
            .Where(x => !string.Equals(x.Key, "sign", StringComparison.Ordinal))
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => $"{x.Key}={x.Value}"));

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(
            rsa.SignData(Encoding.UTF8.GetBytes(canonical), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private static JsonElement GetResult(JsonElement root, string key)
        => root.TryGetProperty(key, out var result)
            ? result
            : throw new InvalidOperationException($"Alipay response missing {key}.");
}

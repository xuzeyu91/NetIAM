using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Internal;
using NetIAM.Connectors.Models;

namespace NetIAM.Connectors.Providers;

/// <summary>GitHub OAuth2 connector.</summary>
public sealed class GitHubAuthConnector(HttpClient httpClient) : IExternalAuthConnector
{
    public ConnectorProviderType ProviderType => ConnectorProviderType.GitHub;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var clientId = ConnectorConfig.RequiredStringAny(config, "clientId", "appId");
        var redirectUri = UrlEncoder.Default.Encode($"{request.CallbackBaseUri.TrimEnd('/')}/login/github/{provider.Code}");
        var state = UrlEncoder.Default.Encode(request.State);
        var scope = UrlEncoder.Default.Encode(ConnectorConfig.OptionalString(config, "scope", "user:email"));
        return Task.FromResult(
            $"https://github.com/login/oauth/authorize?client_id={clientId}&redirect_uri={redirectUri}&scope={scope}&state={state}");
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var clientId = ConnectorConfig.RequiredStringAny(config, "clientId", "appId");
        var clientSecret = ConnectorConfig.RequiredStringAny(config, "clientSecret", "appSecret");
        var payload = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = callback.AuthorizationCode
        };
        if (!string.IsNullOrWhiteSpace(callback.RedirectUri))
        {
            payload["redirect_uri"] = callback.RedirectUri;
        }

        using var response = await httpClient.SendAsyncWithGovernance(
            "github-auth",
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, "https://github.com/login/oauth/access_token")
                {
                    Content = new FormUrlEncodedContent(payload)
                };
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return request;
            },
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).RootElement;
        var token = json.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("GitHub access_token missing.");
        var expiresIn = json.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var parsed)
            ? parsed
            : 28800;
        return new ExternalUserAccessToken(token, DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.SendAsyncWithGovernance(
            "github-auth",
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.AccessToken);
                request.Headers.UserAgent.ParseAdd("NetIAM-Connectors/1.0");
                return request;
            },
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonDocument.Parse(rawJson).RootElement;
        var openId = json.TryGetProperty("id", out var id) ? id.ToString() : null;
        if (string.IsNullOrWhiteSpace(openId))
        {
            throw new InvalidOperationException("GitHub user profile missing id.");
        }

        var email = json.TryGetProperty("email", out var emailNode) ? emailNode.GetString() : null;
        if (string.IsNullOrWhiteSpace(email))
        {
            email = await ReadPrimaryEmailAsync(accessToken.AccessToken, cancellationToken);
        }

        return new ExternalUserProfile(
            openId,
            null,
            json.TryGetProperty("login", out var login) ? login.GetString() : null,
            email,
            null,
            json.TryGetProperty("avatar_url", out var avatar) ? avatar.GetString() : null,
            rawJson);
    }

    private async Task<string?> ReadPrimaryEmailAsync(string token, CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsyncWithGovernance(
            "github-auth",
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user/emails");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.UserAgent.ParseAdd("NetIAM-Connectors/1.0");
                return request;
            },
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).RootElement;
        if (json.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return json.EnumerateArray()
            .Where(x => x.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.True)
            .Select(x => x.TryGetProperty("email", out var value) ? value.GetString() : null)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
    }
}

/// <summary>Gitee OAuth2 connector.</summary>
public sealed class GiteeAuthConnector(HttpClient httpClient) : IExternalAuthConnector
{
    public ConnectorProviderType ProviderType => ConnectorProviderType.Gitee;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var clientId = ConnectorConfig.RequiredStringAny(config, "clientId", "appId");
        var redirectUri = UrlEncoder.Default.Encode($"{request.CallbackBaseUri.TrimEnd('/')}/login/gitee/{provider.Code}");
        var state = UrlEncoder.Default.Encode(request.State);
        return Task.FromResult(
            $"https://gitee.com/oauth/authorize?client_id={clientId}&redirect_uri={redirectUri}&response_type=code&scope=user_info&state={state}");
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var payload = new Dictionary<string, string>
        {
            ["client_id"] = ConnectorConfig.RequiredStringAny(config, "clientId", "appId"),
            ["client_secret"] = ConnectorConfig.RequiredStringAny(config, "clientSecret", "appSecret"),
            ["grant_type"] = "authorization_code",
            ["code"] = callback.AuthorizationCode,
            ["redirect_uri"] = callback.RedirectUri
                ?? $"{ConnectorConfig.OptionalString(config, "callbackBaseUri")}/login/gitee/{provider.Code}"
        };

        using var response = await httpClient.PostJsonAsyncWithGovernance(
            "gitee-auth", "https://gitee.com/oauth/token", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).RootElement;
        var token = json.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Gitee access_token missing.");
        var expiresIn = json.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var parsed)
            ? parsed
            : 86400;
        return new ExternalUserAccessToken(token, DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var url = $"https://gitee.com/api/v5/user?access_token={Uri.EscapeDataString(accessToken.AccessToken)}";
        using var response = await httpClient.GetAsyncWithGovernance("gitee-auth", url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonDocument.Parse(rawJson).RootElement;
        var openId = json.TryGetProperty("id", out var id) ? id.ToString() : null;
        if (string.IsNullOrWhiteSpace(openId))
        {
            throw new InvalidOperationException("Gitee user profile missing id.");
        }

        return new ExternalUserProfile(
            openId,
            null,
            json.TryGetProperty("login", out var login) ? login.GetString() : null,
            json.TryGetProperty("email", out var email) ? email.GetString() : null,
            null,
            json.TryGetProperty("avatar_url", out var avatar) ? avatar.GetString() : null,
            rawJson);
    }
}

/// <summary>QQ Connect OAuth2 connector.</summary>
public sealed class QQAuthConnector(HttpClient httpClient) : IExternalAuthConnector
{
    private static readonly JsonSerializerOptions PayloadOptions = new(JsonSerializerDefaults.Web);

    public ConnectorProviderType ProviderType => ConnectorProviderType.QQ;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var redirectUri = UrlEncoder.Default.Encode($"{request.CallbackBaseUri.TrimEnd('/')}/login/qq/{provider.Code}");
        var state = UrlEncoder.Default.Encode(request.State);
        return Task.FromResult(
            $"https://graph.qq.com/oauth2.0/authorize?response_type=code&client_id={appId}&redirect_uri={redirectUri}&state={state}&scope=get_user_info");
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var appKey = ConnectorConfig.RequiredStringAny(config, "appKey", "clientSecret", "appSecret");
        var url = "https://graph.qq.com/oauth2.0/token"
                  + $"?grant_type=authorization_code&client_id={Uri.EscapeDataString(appId)}"
                  + $"&client_secret={Uri.EscapeDataString(appKey)}"
                  + $"&code={Uri.EscapeDataString(callback.AuthorizationCode)}"
                  + $"&state={Uri.EscapeDataString(callback.State)}"
                  + $"&redirect_uri={Uri.EscapeDataString(callback.RedirectUri ?? string.Empty)}";
        using var tokenResponse = await httpClient.GetAsyncWithGovernance("qq-auth", url, cancellationToken);
        tokenResponse.EnsureSuccessStatusCode();
        var tokenValues = ParseQuery(await tokenResponse.Content.ReadAsStringAsync(cancellationToken));
        var token = tokenValues.GetValueOrDefault("access_token");
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("QQ access_token missing.");
        }

        using var meResponse = await httpClient.GetAsyncWithGovernance(
            "qq-auth",
            $"https://graph.qq.com/oauth2.0/me?access_token={Uri.EscapeDataString(token)}",
            cancellationToken);
        meResponse.EnsureSuccessStatusCode();
        var meJson = ExtractJsonCallback(await meResponse.Content.ReadAsStringAsync(cancellationToken));
        var openId = meJson.TryGetProperty("openid", out var openIdNode) ? openIdNode.GetString() : null;
        if (string.IsNullOrWhiteSpace(openId))
        {
            throw new InvalidOperationException("QQ openid missing.");
        }

        var expiresIn = int.TryParse(tokenValues.GetValueOrDefault("expires_in"), out var parsed) ? parsed : 7776000;
        var payload = JsonSerializer.Serialize(new { token, appId, openId });
        return new ExternalUserAccessToken(
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)),
            DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Deserialize<QqTokenPayload>(
            System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(accessToken.AccessToken)),
            PayloadOptions)
            ?? throw new InvalidOperationException("Invalid QQ token payload.");
        var url = "https://graph.qq.com/user/get_user_info"
                  + $"?access_token={Uri.EscapeDataString(payload.Token)}"
                  + $"&oauth_consumer_key={Uri.EscapeDataString(payload.AppId)}"
                  + $"&openid={Uri.EscapeDataString(payload.OpenId)}";
        using var response = await httpClient.GetAsyncWithGovernance("qq-auth", url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonDocument.Parse(rawJson).RootElement;
        return new ExternalUserProfile(
            payload.OpenId,
            null,
            json.TryGetProperty("nickname", out var nickname) ? nickname.GetString() : null,
            null,
            null,
            json.TryGetProperty("figureurl_qq_1", out var avatar) ? avatar.GetString() : null,
            rawJson);
    }

    private sealed record QqTokenPayload(string Token, string AppId, string OpenId);

    internal static Dictionary<string, string> ParseQuery(string value)
        => value.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(
                parts => Uri.UnescapeDataString(parts[0]),
                parts => Uri.UnescapeDataString(parts[1]),
                StringComparer.OrdinalIgnoreCase);

    private static JsonElement ExtractJsonCallback(string value)
    {
        var start = value.IndexOf('{');
        var end = value.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            throw new InvalidOperationException("QQ openid response is not a JSON callback.");
        }

        return JsonDocument.Parse(value[start..(end + 1)]).RootElement.Clone();
    }
}

/// <summary>WeChat web QR login connector.</summary>
public sealed class WeChatAuthConnector(HttpClient httpClient) : IExternalAuthConnector
{
    private static readonly JsonSerializerOptions PayloadOptions = new(JsonSerializerDefaults.Web);

    public ConnectorProviderType ProviderType => ConnectorProviderType.WeChat;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var redirectUri = UrlEncoder.Default.Encode($"{request.CallbackBaseUri.TrimEnd('/')}/login/wechat/{provider.Code}");
        var state = UrlEncoder.Default.Encode(request.State);
        return Task.FromResult(
            $"https://open.weixin.qq.com/connect/qrconnect?appid={appId}&redirect_uri={redirectUri}&response_type=code&scope=snsapi_login&state={state}#wechat_redirect");
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var appId = ConnectorConfig.RequiredStringAny(config, "appId", "clientId");
        var secret = ConnectorConfig.RequiredStringAny(config, "appSecret", "secret", "clientSecret");
        var url = "https://api.weixin.qq.com/sns/oauth2/access_token"
                  + $"?appid={Uri.EscapeDataString(appId)}&secret={Uri.EscapeDataString(secret)}"
                  + $"&code={Uri.EscapeDataString(callback.AuthorizationCode)}&grant_type=authorization_code";
        using var response = await httpClient.GetAsyncWithGovernance("wechat-auth", url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonDocument.Parse(rawJson).RootElement;
        ThrowIfApiError(json, "WeChat");
        var token = json.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("WeChat access_token missing.");
        var openId = json.GetProperty("openid").GetString()
            ?? throw new InvalidOperationException("WeChat openid missing.");
        var unionId = json.TryGetProperty("unionid", out var unionIdNode) ? unionIdNode.GetString() : null;
        var expiresIn = json.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var parsed)
            ? parsed
            : 7200;

        var payload = JsonSerializer.Serialize(new { token, openId, unionId });
        return new ExternalUserAccessToken(
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload)),
            DateTimeOffset.UtcNow.AddSeconds(expiresIn));
    }

    public async Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Deserialize<WeChatTokenPayload>(
            System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(accessToken.AccessToken)),
            PayloadOptions)
            ?? throw new InvalidOperationException("Invalid WeChat token payload.");
        var url = $"https://api.weixin.qq.com/sns/userinfo?access_token={Uri.EscapeDataString(payload.Token)}&openid={Uri.EscapeDataString(payload.OpenId)}";
        using var response = await httpClient.GetAsyncWithGovernance("wechat-auth", url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonDocument.Parse(rawJson).RootElement;
        ThrowIfApiError(json, "WeChat");
        return new ExternalUserProfile(
            payload.OpenId,
            payload.UnionId,
            json.TryGetProperty("nickname", out var nickname) ? nickname.GetString() : null,
            null,
            null,
            json.TryGetProperty("headimgurl", out var avatar) ? avatar.GetString() : null,
            rawJson);
    }

    private sealed record WeChatTokenPayload(string Token, string OpenId, string? UnionId);

    private static void ThrowIfApiError(JsonElement json, string provider)
    {
        if (json.TryGetProperty("errcode", out var code) && code.GetInt32() != 0)
        {
            var message = json.TryGetProperty("errmsg", out var messageNode) ? messageNode.GetString() : "unknown";
            throw new InvalidOperationException($"{provider} API error ({code.GetInt32()}): {message}");
        }
    }
}

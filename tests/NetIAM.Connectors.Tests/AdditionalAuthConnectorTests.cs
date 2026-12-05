using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Models;
using NetIAM.Connectors.Providers;
using NetIAM.Connectors.Services;

namespace NetIAM.Connectors.Tests;

public sealed class AdditionalAuthConnectorTests
{
    private sealed class FakeHttpHandler(params string[] responses) : HttpMessageHandler
    {
        private readonly Queue<string> _responses = new(responses);

        public List<string> RequestUrls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_responses.Dequeue(), Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class CapturingDelivery : IAuthCodeDelivery
    {
        public string? LastCode { get; private set; }
        public AuthCodeChannel LastChannel { get; private set; }
        public string? LastDestination { get; private set; }

        public Task SendAsync(AuthCodeChannel channel, string destination, string code, CancellationToken cancellationToken = default)
        {
            LastChannel = channel;
            LastDestination = destination;
            LastCode = code;
            return Task.CompletedTask;
        }
    }

    private static ExternalAuthRequest Request(string loginHint = "")
        => new("tenant-default", "code", "https://iam.example.com", "state-1", loginHint);

    private static ExternalAuthCallback Callback(string code, string loginHint = "")
        => new("tenant-default", "code", code, "state-1", "https://iam.example.com/login/mail/code", loginHint);

    [Fact]
    public async Task GitHub_OAuthFlow_MapsProfileAndPrimaryEmail()
    {
        var handler = new FakeHttpHandler(
            """{"access_token":"gh-token","expires_in":28800}""",
            """{"id":123,"login":"octocat","name":"Cat","avatar_url":"https://avatar"}""",
            """[{"email":"primary@example.com","primary":true,"verified":true}]""");
        var connector = new GitHubAuthConnector(new HttpClient(handler));
        var provider = new IdentityProviderSettings("code", """{"clientId":"gh-client","clientSecret":"gh-secret"}""");

        var url = await connector.BuildAuthorizeUrlAsync(provider, Request());
        var token = await connector.ExchangeTokenAsync(provider, Callback("oauth-code"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Contains("github.com/login/oauth/authorize", url);
        Assert.Contains("client_id=gh-client", url);
        Assert.Equal("gh-token", token.AccessToken);
        Assert.Equal("123", profile.OpenId);
        Assert.Equal("octocat", profile.Name);
        Assert.Equal("primary@example.com", profile.Email);
        Assert.Contains(handler.RequestUrls, x => x.Contains("api.github.com/user/emails"));
    }

    [Fact]
    public async Task Gitee_OAuthFlow_MapsProfile()
    {
        var handler = new FakeHttpHandler(
            """{"access_token":"gitee-token","expires_in":86400}""",
            """{"id":456,"login":"gitee-user","email":"user@gitee.com","avatar_url":"https://avatar"}""");
        var connector = new GiteeAuthConnector(new HttpClient(handler));
        var provider = new IdentityProviderSettings("code", """{"clientId":"gitee-client","clientSecret":"gitee-secret"}""");

        var url = await connector.BuildAuthorizeUrlAsync(provider, Request());
        var token = await connector.ExchangeTokenAsync(provider, Callback("oauth-code"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Contains("gitee.com/oauth/authorize", url);
        Assert.Equal("gitee-token", token.AccessToken);
        Assert.Equal("456", profile.OpenId);
        Assert.Equal("user@gitee.com", profile.Email);
    }

    [Fact]
    public async Task QQ_OAuthFlow_ParsesQueryTokenAndJsonCallback()
    {
        var handler = new FakeHttpHandler(
            "access_token=qq-token&expires_in=7776000&refresh_token=r",
            "callback( {\"client_id\":\"app\",\"openid\":\"qq-openid\"} );",
            """{"nickname":"QQ User","figureurl_qq_1":"https://avatar"}""");
        var connector = new QQAuthConnector(new HttpClient(handler));
        var provider = new IdentityProviderSettings("code", """{"appId":"app","appKey":"key"}""");

        var url = await connector.BuildAuthorizeUrlAsync(provider, Request());
        var token = await connector.ExchangeTokenAsync(provider, Callback("oauth-code"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Contains("graph.qq.com/oauth2.0/authorize", url);
        Assert.Equal("qq-openid", profile.OpenId);
        Assert.Equal("QQ User", profile.Name);
        Assert.Contains(handler.RequestUrls, x => x.Contains("oauth_consumer_key=app"));
    }

    [Fact]
    public async Task WeChat_OAuthFlow_MapsUnionId()
    {
        var handler = new FakeHttpHandler(
            """{"access_token":"wx-token","openid":"wx-openid","unionid":"wx-union","expires_in":7200}""",
            """{"nickname":"WeChat User","headimgurl":"https://avatar"}""");
        var connector = new WeChatAuthConnector(new HttpClient(handler));
        var provider = new IdentityProviderSettings("code", """{"appId":"wx-app","appSecret":"wx-secret"}""");

        var url = await connector.BuildAuthorizeUrlAsync(provider, Request());
        var token = await connector.ExchangeTokenAsync(provider, Callback("oauth-code"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Contains("open.weixin.qq.com/connect/qrconnect", url);
        Assert.Contains("scope=snsapi_login", url);
        Assert.Equal("wx-openid", profile.OpenId);
        Assert.Equal("wx-union", profile.UnionId);
        Assert.Equal("WeChat User", profile.Name);
    }

    [Fact]
    public void Alipay_Sign_CanBeVerifiedWithPublicKey()
    {
        using var rsa = RSA.Create(2048);
        var parameters = new SortedDictionary<string, string>
        {
            ["app_id"] = "app",
            ["method"] = "alipay.system.oauth.token",
            ["sign_type"] = "RSA2"
        };

        var signature = AlipayAuthConnector.Sign(parameters, rsa.ExportPkcs8PrivateKeyPem());

        Assert.True(rsa.VerifyData(
            Encoding.UTF8.GetBytes("app_id=app&method=alipay.system.oauth.token&sign_type=RSA2"),
            Convert.FromBase64String(signature),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public async Task Alipay_OAuthFlow_MapsProfileFromGateway()
    {
        var handler = new FakeHttpHandler(
            """{"alipay_system_oauth_token_response":{"access_token":"ali-token","user_id":"ali-user","expires_in":3600},"sign":"x"}""",
            """{"alipay_user_info_share_response":{"user_id":"ali-user","nick_name":"Ali User","email":"ali@example.com"},"sign":"x"}""");
        var connector = new AlipayAuthConnector(new HttpClient(handler));
        using var rsa = RSA.Create(2048);
        var config = System.Text.Json.JsonSerializer.Serialize(new
        {
            appId = "ali-app",
            privateKeyPem = rsa.ExportPkcs8PrivateKeyPem(),
            gatewayUrl = "https://gateway.example.com/api"
        });
        var provider = new IdentityProviderSettings("code", config);

        var url = await connector.BuildAuthorizeUrlAsync(provider, Request());
        var token = await connector.ExchangeTokenAsync(provider, Callback("oauth-code"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Contains("openauth.alipay.com/oauth2/publicAppAuthorize.htm", url);
        Assert.Equal("ali-user", profile.OpenId);
        Assert.Equal("Ali User", profile.Name);
        Assert.Equal("ali@example.com", profile.Email);
        Assert.All(handler.RequestUrls, x => Assert.Contains("gateway.example.com", x));
    }

    [Fact]
    public async Task Mail_CodeFlow_IsOneTimeAndMapsProfile()
    {
        var store = new InMemoryAuthCodeStore();
        var delivery = new CapturingDelivery();
        var connector = new MailAuthConnector(store, delivery);
        var provider = new IdentityProviderSettings("mail-code", "{}");

        await connector.SendCodeAsync(provider, "user@example.com");
        Assert.NotNull(delivery.LastCode);
        Assert.Equal(AuthCodeChannel.Mail, delivery.LastChannel);

        var token = await connector.ExchangeTokenAsync(provider, Callback(delivery.LastCode!, "user@example.com"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Equal("user@example.com", profile.OpenId);
        Assert.Equal("user@example.com", profile.Email);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connector.ExchangeTokenAsync(provider, Callback(delivery.LastCode!, "user@example.com")));
    }

    [Fact]
    public async Task Mail_CodeFlow_RejectsDifferentDestination()
    {
        var store = new InMemoryAuthCodeStore();
        var delivery = new CapturingDelivery();
        var connector = new MailAuthConnector(store, delivery);
        var provider = new IdentityProviderSettings("mail-code", "{}");

        await connector.SendCodeAsync(provider, "user@example.com");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connector.ExchangeTokenAsync(provider, Callback(delivery.LastCode!, "other@example.com")));
    }

    [Fact]
    public async Task Sms_CodeFlow_MapsPhoneNumber()
    {
        var store = new InMemoryAuthCodeStore();
        var delivery = new CapturingDelivery();
        var connector = new SmsAuthConnector(store, delivery);
        var provider = new IdentityProviderSettings("sms-code", "{}");

        await connector.SendCodeAsync(provider, "+8613800000000");
        var token = await connector.ExchangeTokenAsync(provider, Callback(delivery.LastCode!, "+8613800000000"));
        var profile = await connector.GetUserProfileAsync(provider, token);

        Assert.Equal(AuthCodeChannel.Sms, delivery.LastChannel);
        Assert.Equal("+8613800000000", profile.OpenId);
        Assert.Equal("+8613800000000", profile.Mobile);
    }

    [Fact]
    public void AddNetIamConnectors_RegistersAllEiamAuthenticationModules()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNetIamConnectors();
        using var provider = services.BuildServiceProvider();

        Assert.Equal(10, provider.GetServices<IExternalAuthConnector>().Count());
        Assert.Equal(2, provider.GetServices<ICodeAuthConnector>().Count());
        var factory = provider.GetRequiredService<IExternalAuthConnectorFactory>();
        foreach (var type in Enum.GetValues<ConnectorProviderType>())
        {
            Assert.Equal(type, factory.Resolve(type).ProviderType);
        }
    }
}

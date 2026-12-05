using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Models;
using NetIAM.Connectors.Providers;
using NetIAM.Connectors.Services;

namespace NetIAM.Connectors.Tests;

public sealed class AccountBindingPolicyTests
{
    [Fact]
    public void Resolve_ExistingBinding_Wins()
    {
        var status = AccountBindingPolicy.Resolve("user-bound", "user-matched");

        Assert.Equal(ConnectorBindingStatus.Bound, status);
    }

    [Fact]
    public void Resolve_NoBinding_WithExternalIdMatch_AutoBinds()
    {
        var status = AccountBindingPolicy.Resolve(null, "user-matched");

        Assert.Equal(ConnectorBindingStatus.AutoBound, status);
    }

    [Fact]
    public void Resolve_WithoutBindingOrMatch_PendsBinding()
    {
        var status = AccountBindingPolicy.Resolve(null, null);

        Assert.Equal(ConnectorBindingStatus.PendingBinding, status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_BlankIdentifiers_AreTreatedAsMissing(string value)
    {
        Assert.Equal(ConnectorBindingStatus.PendingBinding, AccountBindingPolicy.Resolve(value, value));
    }
}

public sealed class ConnectorFactoryTests
{
    [Fact]
    public void ExternalAuthFactory_ResolvesAllBuiltInProviders()
    {
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var factory = new ExternalAuthConnectorFactory([
            new DingTalkAuthConnector(new HttpClient()),
            new FeishuAuthConnector(new HttpClient()),
            new WeComAuthConnector(new HttpClient(), memoryCache)
        ]);

        Assert.Equal(ConnectorProviderType.DingTalk, factory.Resolve(ConnectorProviderType.DingTalk).ProviderType);
        Assert.Equal(ConnectorProviderType.Feishu, factory.Resolve(ConnectorProviderType.Feishu).ProviderType);
        Assert.Equal(ConnectorProviderType.WeCom, factory.Resolve(ConnectorProviderType.WeCom).ProviderType);
        Assert.Throws<InvalidOperationException>(() => factory.Resolve((ConnectorProviderType)99));
    }

    [Fact]
    public void DirectoryFactory_ResolvesAllBuiltInProviders()
    {
        var factory = new DirectorySyncConnectorFactory([
            new DingTalkDirectorySyncConnector(new HttpClient()),
            new FeishuDirectorySyncConnector(new HttpClient()),
            new WeComDirectorySyncConnector(new HttpClient())
        ]);

        Assert.Equal(ConnectorProviderType.DingTalk, factory.Resolve(ConnectorProviderType.DingTalk).ProviderType);
        Assert.Equal(ConnectorProviderType.Feishu, factory.Resolve(ConnectorProviderType.Feishu).ProviderType);
        Assert.Equal(ConnectorProviderType.WeCom, factory.Resolve(ConnectorProviderType.WeCom).ProviderType);
        Assert.Throws<InvalidOperationException>(() => factory.Resolve((ConnectorProviderType)99));
    }
}

public sealed class DirectoryConnectorMockTests
{
    private const string MockConfig =
        """
        {
          "useMock": true,
          "mockOrganizations": [
            { "externalId": "dept-1", "name": "Engineering", "parentExternalId": null }
          ],
          "mockUsers": [
            {
              "externalId": "u-1",
              "username": "alice",
              "displayName": "Alice",
              "email": "alice@example.com",
              "mobile": "13800000000",
              "departmentExternalId": "dept-1"
            }
          ]
        }
        """;

    public static IEnumerable<object[]> Connectors =>
    [
        [new DingTalkDirectorySyncConnector(new HttpClient())],
        [new FeishuDirectorySyncConnector(new HttpClient())],
        [new WeComDirectorySyncConnector(new HttpClient())]
    ];

    [Theory]
    [MemberData(nameof(Connectors))]
    public async Task PullDirectory_WithMockConfig_ReturnsConfiguredSnapshots(IDirectorySyncConnector connector)
    {
        var source = new IdentitySourceSettings("mock-source", MockConfig);

        var organizations = await connector.PullOrganizationsAsync(source);
        var users = await connector.PullUsersAsync(source);

        var organization = Assert.Single(organizations);
        Assert.Equal("dept-1", organization.ExternalId);
        Assert.Equal("Engineering", organization.Name);
        Assert.Null(organization.ParentExternalId);

        var user = Assert.Single(users);
        Assert.Equal("u-1", user.ExternalId);
        Assert.Equal("alice", user.Username);
        Assert.Equal("Alice", user.DisplayName);
        Assert.Equal("alice@example.com", user.Email);
        Assert.Equal("dept-1", user.DepartmentExternalId);
    }

    [Fact]
    public async Task NormalizeWebhook_ParsesProviderSpecificPayloads()
    {
        var source = new IdentitySourceSettings("mock-source", "{}");

        var dingtalk = await new DingTalkDirectorySyncConnector(new HttpClient())
            .NormalizeWebhookAsync(source, """{"EventType":"user_add","UserId":"u-2"}""");
        var feishu = await new FeishuDirectorySyncConnector(new HttpClient())
            .NormalizeWebhookAsync(source, """{"type":"user.created","open_id":"ou-2"}""");
        var wecom = await new WeComDirectorySyncConnector(new HttpClient())
            .NormalizeWebhookAsync(source, """{"ChangeType":"update_user","UserID":"u-3"}""");

        Assert.NotNull(dingtalk);
        Assert.Equal("user_add", dingtalk.EventType);
        Assert.Equal("u-2", dingtalk.ExternalId);
        Assert.NotNull(feishu);
        Assert.Equal("user.created", feishu.EventType);
        Assert.Equal("ou-2", feishu.ExternalId);
        Assert.NotNull(wecom);
        Assert.Equal("update_user", wecom.EventType);
        Assert.Equal("u-3", wecom.ExternalId);
    }

    [Fact]
    public async Task NormalizeWebhook_FeishuChallenge_IsReturnedAsEvent()
    {
        var result = await new FeishuDirectorySyncConnector(new HttpClient())
            .NormalizeWebhookAsync(new IdentitySourceSettings("mock-source", "{}"), """{"challenge":"verify-token"}""");

        Assert.NotNull(result);
        Assert.Equal("challenge", result.EventType);
        Assert.Equal("verify-token", result.ExternalId);
    }
}

public sealed class AuthConnectorAuthorizeUrlTests
{
    [Fact]
    public async Task DingTalk_BuildAuthorizeUrl_UsesConfiguredAppKeyAndCorpId()
    {
        var connector = new DingTalkAuthConnector(new HttpClient());
        var provider = new IdentityProviderSettings("dingtalk-corp", """{"appKey":"app-key","corpId":"corp-1"}""");

        var url = await connector.BuildAuthorizeUrlAsync(
            provider,
            new ExternalAuthRequest("tenant", "dingtalk-corp", "https://iam.example.com", "state-1"));

        Assert.Contains("login.dingtalk.com/oauth2/auth", url);
        Assert.Contains("client_id=app-key", url);
        Assert.Contains("corpId=corp-1", url);
        Assert.Contains("state=state-1", url);
    }

    [Fact]
    public async Task Feishu_BuildAuthorizeUrl_UsesConfiguredClientId()
    {
        var connector = new FeishuAuthConnector(new HttpClient());
        var provider = new IdentityProviderSettings("feishu-corp", """{"clientId":"cli-1"}""");

        var url = await connector.BuildAuthorizeUrlAsync(
            provider,
            new ExternalAuthRequest("tenant", "feishu-corp", "https://iam.example.com", "state-2"));

        Assert.Contains("passport.feishu.cn", url);
        Assert.Contains("client_id=cli-1", url);
        Assert.Contains("state=state-2", url);
    }

    [Fact]
    public async Task WeCom_BuildAuthorizeUrl_UsesConfiguredCorpAndAgent()
    {
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var connector = new WeComAuthConnector(new HttpClient(), memoryCache);
        var provider = new IdentityProviderSettings("wecom-corp", """{"corpId":"corp-1","agentId":"1000002"}""");

        var url = await connector.BuildAuthorizeUrlAsync(
            provider,
            new ExternalAuthRequest("tenant", "wecom-corp", "https://iam.example.com", "state-3"));

        Assert.Contains("open.work.weixin.qq.com", url);
        Assert.Contains("appid=corp-1", url);
        Assert.Contains("agentid=1000002", url);
    }

    [Fact]
    public async Task MissingRequiredConfig_ThrowsMeaningfulError()
    {
        var connector = new DingTalkAuthConnector(new HttpClient());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connector.BuildAuthorizeUrlAsync(
                new IdentityProviderSettings("dingtalk-corp", "{}"),
                new ExternalAuthRequest("tenant", "dingtalk-corp", "https://iam.example.com", "state")));

        Assert.Contains("appKey", exception.Message);
    }
}

public sealed class ConnectorDependencyInjectionTests
{
    [Fact]
    public void AddNetIamConnectors_RegistersFactoriesAndAllConnectors()
    {
        var services = new ServiceCollection();
        services.AddNetIamConnectors();

        using var provider = services.BuildServiceProvider();

        Assert.Equal(10, provider.GetServices<IExternalAuthConnector>().Count());
        Assert.Equal(3, provider.GetServices<IDirectorySyncConnector>().Count());
        Assert.IsType<ExternalAuthConnectorFactory>(provider.GetRequiredService<IExternalAuthConnectorFactory>());
        Assert.IsType<DirectorySyncConnectorFactory>(provider.GetRequiredService<IDirectorySyncConnectorFactory>());
        Assert.Equal(
            ConnectorProviderType.Feishu,
            provider.GetRequiredService<IExternalAuthConnectorFactory>().Resolve(ConnectorProviderType.Feishu).ProviderType);
    }
}

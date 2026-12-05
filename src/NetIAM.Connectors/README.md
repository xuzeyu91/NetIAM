# NetIAM.Connectors

Reusable IAM integration core extracted from [NetIAM](https://github.com/xuzeyu91/NetIAM).
It contains the provider-facing part of an IAM platform so it can be consumed by any .NET
application (or published as a standalone NuGet package) without taking a dependency on the
NetIAM server, EF Core, ASP.NET Identity or the database schema.

## What is inside

- Provider-agnostic abstractions: `IExternalAuthConnector`, `IDirectorySyncConnector` and their factories.
- Transport models: auth request/callback, user profile/token, directory org/user snapshots and normalized events.
- Configuration models: `IdentityProviderSettings` / `IdentitySourceSettings` backed by JSON config.
- Built-in connectors: DingTalk, Feishu, WeCom, Alipay, GitHub, Gitee, QQ, WeChat, Mail and SMS for external SSO; DingTalk, Feishu and WeCom also support directory sync.
- One-time code abstraction (`IAuthCodeStore` / `IAuthCodeDelivery`) for the Mail and SMS connectors, with an in-memory hashed-code store by default.
- Outbound HTTP governance: retry/backoff, `Retry-After` handling and per-provider rate limiting.
- Account binding policy: eIAM-style `Bound` / `AutoBound` / `PendingBinding` resolution.
- DI registration via `AddNetIamConnectors()`.

## Install

```
dotnet add package NetIAM.Connectors
```

## Register

```csharp
using NetIAM.Connectors;

builder.Services.AddNetIamConnectors();
```

## External SSO

```csharp
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Models;

var connector = providerFactory.Resolve(ConnectorProviderType.DingTalk);

var settings = new IdentityProviderSettings("corp-dingtalk", configJson);
var url = await connector.BuildAuthorizeUrlAsync(
    settings,
    new ExternalAuthRequest("tenant-default", settings.Code, callbackBaseUri, state));

// callback ...
var token = await connector.ExchangeTokenAsync(settings, callback);
var profile = await connector.GetUserProfileAsync(settings, token);
```

## Directory sync

```csharp
var source = new IdentitySourceSettings("corp-feishu", basicConfigJson);
var sync = directoryFactory.Resolve(ConnectorProviderType.Feishu);

var organizations = await sync.PullOrganizationsAsync(source);
var users = await sync.PullUsersAsync(source);
var webhookEvent = await sync.NormalizeWebhookAsync(source, payload);
```

Both connectors support a `useMock` config flag with `mockOrganizations` / `mockUsers`
entries for local development without vendor credentials.

## Binding policy

```csharp
using NetIAM.Connectors.Services;

var status = AccountBindingPolicy.Resolve(existingBindUserId, matchedUserId);
// Bound         -> existing identity-provider binding wins
// AutoBound     -> matched user by ExternalId == provider openId
// PendingBinding -> caller must complete explicit bind
```

## License

MIT

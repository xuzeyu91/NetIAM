# Single Logout Interoperability Matrix

NetIAM implements both OIDC RP-initiated logout and SAML 2.0 Single Logout. This document
records the supported bindings, endpoints and verification status against the eIAM reference
modules (`eiam-protocol-oidc`, `eiam-protocol-jwt`, `eiam-protocol-form`).

## OIDC

| Capability | Endpoint | Implementation | Verified by |
|---|---|---|---|
| RP-initiated logout | `GET /connect/endsession` | OpenIddict server + passthrough controller | `NetIAM.Platform.Tests` (client registration, scope policy) |
| `post_logout_redirect_uri` validation | same | `IOpenIddictApplicationManager.ValidatePostLogoutRedirectUriAsync` | code path in `OidcController.EndSession` |
| `id_token_hint` / `client_id` / `state` | same | accepted from the logout request query | code path in `OidcController.EndSession` |
| Front-channel logout | same | `<iframe>` calls per registered `frontChannelLogoutUris` with `sid` and `iss` | `OidcController.EndSession` + app OIDC config |
| Back-channel logout | - | not enabled in eIAM reference; use token revocation | `ISessionTerminationService` |
| Session revocation | `POST /api/admin/monitor/sessions/{sid}/revoke`, `POST /api/portal/sessions/{sid}/revoke` | revokes OpenIddict tokens and authorizations | `NetIAM.E2E.Tests.SessionRevocation_ShouldBlockSubsequentRequests_WithSameSessionId` |

Client bootstrap supports `RedirectUris`, `PostLogoutRedirectUris` and
`FrontChannelLogoutUri` is configured through the app OIDC detail config
(`frontChannelLogoutUris`):

```
POST /api/bootstrap/oidc/clients
{
  "clientId": "erp",
  "clientSecret": "...",
  "displayName": "ERP",
  "redirectUris": ["https://erp.example.com/callback"],
  "postLogoutRedirectUris": ["https://erp.example.com/logged-out"]
}

PUT /api/admin/app/sso-configs?appId={appId}
{
  "ssoMode": 1,
  "configJson": "{\"clientId\":\"erp\",\"frontChannelLogoutUris\":[\"https://erp.example.com/fc-logout\"]}",
  "enabled": true
}
```

## SAML 2.0

| Capability | Endpoint | Binding | Implementation | Verified by |
|---|---|---|---|---|
| IdP-initiated logout | `GET /saml2/slo/{spCode}` | HTTP-POST auto-submit | signed `LogoutRequest` | `SamlLogoutMessageBuilderTests` |
| SP-initiated logout | `GET|POST /saml2/sls/{spCode}` | HTTP-Redirect / HTTP-POST | signed `LogoutResponse` with `InResponseTo` | `SamlLogoutMessageBuilderTests` |
| Signature | - | XMLDSig | RSA-SHA256, exclusive c14n, `KeyInfo` X509Data | `EncodeSigned_ProducesSignedXmlThatPassesSignatureCheck` |
| NameID mapping | - | - | `user.ExternalId` or `UserName` | `BuildLogoutRequest_ContainsSubjectAndSessionIndex` |
| SessionIndex | - | - | optional query parameter forwarded in the request | same test |
| RelayState | - | - | request value or SP default, HTML-encoded | `BuildAutoPostForm` |

The SAML IdP metadata publishes `SingleSignOnService` and the certificate rollover set,
so SPs can discover the signing key. Logout messages use the same active signing certificate.

## JWT / Form-fill protocol modules

| eIAM module | NetIAM endpoint | Verification |
|---|---|---|
| `eiam-protocol-jwt` | `GET /api/sso/{appCode}/jwt` | `AppSsoTokenHelperTests` (HS256 issue/verify/tamper) |
| `eiam-protocol-form` | `GET /api/sso/{appCode}/form-fill` | `AppSsoTokenHelperTests` (HTML encoding) |
| `eiam-protocol-oidc` | `/connect/authorize`, `/connect/token`, `/connect/introspect`, `/connect/userinfo`, `/connect/endsession` | OpenIddict server + passthrough |

## External authentication modules

All eIAM authentication add-ons are represented by connectors in `NetIAM.Connectors`:

| eIAM module | Connector | Provider enum |
|---|---|---|
| `eiam-authentication-dingtalk` | `DingTalkAuthConnector` | `DingTalk` |
| `eiam-authentication-feishu` | `FeishuAuthConnector` | `Feishu` |
| `eiam-authentication-wecom` | `WeComAuthConnector` | `WeCom` |
| `eiam-authentication-alipay` | `AlipayAuthConnector` (RSA2 signed gateway) | `Alipay` |
| `eiam-authentication-gitee` | `GiteeAuthConnector` | `Gitee` |
| `eiam-authentication-github` | `GitHubAuthConnector` | `GitHub` |
| `eiam-authentication-qq` | `QQAuthConnector` | `QQ` |
| `eiam-authentication-wechat` | `WeChatAuthConnector` | `WeChat` |
| `eiam-authentication-mail` | `MailAuthConnector` + `IAuthCodeDelivery` | `Mail` |
| `eiam-authentication-sms` | `SmsAuthConnector` + `IAuthCodeDelivery` | `Sms` |

Every connector is covered by a fake-HTTP or fake-store test in
`tests/NetIAM.Connectors.Tests`, including factory resolution of all ten provider types.

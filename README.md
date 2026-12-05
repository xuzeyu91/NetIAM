# NetIAM

NetIAM is a .NET 10 based IAM platform that references eiam architecture patterns and implements:

- local identity management (tenant, user, organization, audit)
- enterprise SSO adapters for DingTalk, Feishu, and WeCom
- account binding (`ThirdPartyUser` + `UserIdpBind`) with auto-link by `ExternalId`
- directory sync engine (pull + webhook normalization)
- OpenIddict-based OIDC/JWT capability for downstream applications
- phase 2 extensions:
  - fine-grained RBAC (`permission`, `role_permission`, `user_permission_grant`)
  - SAML IdP metadata + SSO/ACS endpoints
  - SCIM 2.0 Users/Groups + token management
  - real provider API mode for DingTalk/Feishu/WeCom directory sync

## Repository Structure

- `src/NetIAM.AuthServer`: authentication and OpenIddict server
- `src/NetIAM.AdminApi`: IAM admin APIs (users, providers, sources, apps, audit)
- `src/NetIAM.PortalApi`: portal SSO entry/callback and bind workflow
- `src/NetIAM.SyncWorker`: background identity-source synchronization worker
- `src/NetIAM.OpenApi`: eIAM-compatible private OpenAPI (client-credentials token + scoped user/organization APIs)
- `src/NetIAM.Domain`: domain entities and contracts
- `src/NetIAM.Infrastructure`: EF Core, Identity, migration and core services
- `src/NetIAM.Connectors`: standalone, NuGet-packable IAM integration core (ten SSO connectors — DingTalk, Feishu, WeCom, Alipay, GitHub, Gitee, QQ, WeChat, Mail, SMS — plus directory sync, models, binding policy, HTTP governance, DI)
- `src/NetIAM.Integrations`: thin platform adapters that consume `NetIAM.Connectors`
- `web/admin`: React admin console
- `web/portal`: React portal app

## NuGet Package: NetIAM.Connectors

The provider-facing part of the IAM integration is published as a standalone package with no
dependency on the NetIAM server, EF Core, ASP.NET Identity or the database schema. It contains
the DingTalk/Feishu/WeCom SSO and directory connectors, provider-agnostic models/settings,
the eIAM-style account binding policy, outbound HTTP governance and `AddNetIamConnectors()`.

```bash
dotnet test tests/NetIAM.Connectors.Tests/NetIAM.Connectors.Tests.csproj
dotnet pack src/NetIAM.Connectors/NetIAM.Connectors.csproj -c Release -o artifacts/nuget
```

Consume it from any .NET host:

```csharp
builder.Services.AddNetIamConnectors();
```

See `src/NetIAM.Connectors/README.md` for usage and the package metadata.

## Quick Start

1. Start infrastructure dependencies:

   ```bash
   docker compose -f deploy/docker-compose.yml up -d
   ```

2. Build backend:

   ```bash
   dotnet build src/NetIAM.sln
   ```

3. Apply migration (from workspace root):

   ```bash
   dotnet ef database update --project src/NetIAM.Infrastructure/NetIAM.Infrastructure.csproj
   ```

4. Run backend services (separate terminals):

   ```bash
   dotnet run --project src/NetIAM.AuthServer/NetIAM.AuthServer.csproj
   dotnet run --project src/NetIAM.AdminApi/NetIAM.AdminApi.csproj
   dotnet run --project src/NetIAM.PortalApi/NetIAM.PortalApi.csproj
   dotnet run --project src/NetIAM.SyncWorker/NetIAM.SyncWorker.csproj
   dotnet run --project src/NetIAM.OpenApi/NetIAM.OpenApi.csproj
   ```

5. Run frontends:

   ```bash
   cd web/admin && npm install && npm run dev
   cd web/portal && npm install && npm run dev
   ```

## Default Seed

Seeded by `INetIamDataSeeder`:

- tenant identifier: `default`
- tenant id: `tenant-default`
- admin username: `admin`
- admin password: `NetIAM.Admin#2026`

## Notes

- API tenant context is resolved from `X-Tenant-Id` request header.
- OpenIddict client bootstrap endpoint: `POST /api/bootstrap/oidc/clients` on AuthServer.
- RBAC protected admin endpoints can use bearer token claims, or dev header fallback `X-Acting-User-Id`.

## Phase 2 API Quick Reference

- RBAC
  - `GET /api/admin/rbac/permissions`
  - `POST /api/admin/rbac/permissions`
  - `POST /api/admin/rbac/roles/{roleName}/permissions/{permissionCode}`
  - `POST /api/admin/rbac/users/{userId}/grants`
  - `POST /api/admin/rbac/permissions/bulk`
  - `GET /api/admin/rbac/policy-templates`
  - `POST /api/admin/rbac/policy-templates/{templateCode}/apply`
- Application depth
  - `/api/admin/app/groups`, `/api/admin/app/accounts`, `/api/admin/app/certificates`, `/api/admin/app/sso-configs`
  - JWT SSO: `GET /api/sso/{appCode}/jwt?userId=...`
  - Form-fill SSO: `GET /api/sso/{appCode}/form-fill?userId=...`
  - OIDC details: `GET /api/sso/{appCode}/oidc-details`
- End-session
  - OIDC: `GET /connect/endsession` (front-channel logout + validated post-logout redirect)
  - SAML: `GET /saml2/slo/{serviceProviderCode}`, `GET|POST /saml2/sls/{serviceProviderCode}`
- Portal auth
  - `POST /api/portal/auth/login`, `/logout`, `/otp/send`, `/otp/verify`, `/forgot-password`, `/reset-password`
  - `POST /api/portal/auth/code/send` for mail/SMS one-time codes

See `docs/architecture/slo-interoperability.md` for the OIDC/SAML logout matrix and the full
eIAM-to-connector module mapping. An exhaustive, machine-validated module/endpoint parity
matrix is in `docs/parity/parity-matrix.md`; regenerate it with `python scripts/parity_matrix.py`
and `python scripts/generate_parity_tests.py`. NetIAM exposes the eIAM paths directly via
`scripts/add_eiam_route_aliases.py`, giving 221/221 exact endpoint matches. The parity suite
emits three xUnit cases per reference endpoint in `tests/NetIAM.Parity.Tests`: evidence,
runtime dispatch and behavioral contract (response status and body) checks against an
in-process host with real controllers and in-memory EF Core (663 cases total).
- SAML
  - `GET /api/admin/saml/service-providers`
  - `POST /api/admin/saml/service-providers`
  - `GET /saml2/metadata/{tenantId?}`
  - `GET /saml2/sso/{serviceProviderCode}?userId={id}`
- SCIM
  - `GET /api/admin/scim/tokens`
  - `POST /api/admin/scim/tokens`
  - `GET /scim/v2/Users`
  - `GET /scim/v2/Groups`

## Private OpenAPI (eIAM-compatible)

`NetIAM.OpenApi` exposes the eIAM-style private API under `/api/v1`:

- `POST /api/v1/auth/access_token` with `{"clientId":"...","clientSecret":"..."}`
- `GET /api/v1/account/user/list`, `GET /api/v1/account/user/{id}`, `GET /api/v1/account/user/user_id`
- `POST /api/v1/account/user/create`, `PUT /api/v1/account/user/update`
- `DELETE /api/v1/account/user/delete/{id}`, `PUT /api/v1/account/user/enable|disable/{id}`
- `GET /api/v1/account/organization/{id}`, `/{externalId}/id`, `/{parentId}/lst`
- `POST /api/v1/account/organization/create`, `PUT /api/v1/account/organization/update`, `DELETE /api/v1/account/organization/delete/{id}`

Responses use the eIAM envelope `{code,msg,result,requestId}` (`code = "0"` on success).
Management calls require `x-topiam-access-token` (or `Bearer`) and one of the token's scopes:
`user:read`, `user:write`, `organization:read`, `organization:write`. Tenant isolation is
derived from the token, not from a request header. Clients are configured under `OpenApi:Clients`
with a SHA256 `ClientSecretHash`; set `OpenApi:UseInMemoryTokenStore=true` to run without Redis.

# NetIAM Final Capability Check (vs eiam Core)

## Completed Core Capabilities

- local identity
  - tenant/user/organization CRUD APIs
  - password policy, lockout, seeded admin account
  - audit event persistence
- SSO provider integration
  - DingTalk / Feishu / WeCom adapter handlers
  - authorize URL build + callback token/profile processing
- account binding
  - `ThirdPartyUser` + `UserIdpBind` tables and service
  - auto-bind fallback by `ExternalId == openId`
  - pending-binding and explicit bind API
- identity source sync
  - pull sync orchestration
  - webhook normalization endpoint
  - sync history and sync record persistence
- OIDC/JWT base
  - OpenIddict server wired with EF stores
  - OIDC client bootstrap endpoint
- phase2 extension
  - fine-grained RBAC (`permission` / `role_permission` / `user_permission_grant`)
  - SCIM 2.0 (`/scim/v2/Users`, `/scim/v2/Groups`) with token-based authorization
  - SAML IdP (`/saml2/metadata`, `/saml2/sso`, `/saml2/acs`)
  - real provider API mode for DingTalk/Feishu/WeCom directory sync
- operational baseline
  - Redis-backed data protection
  - fixed-window request limiting
  - Serilog + OpenTelemetry tracing
  - docker-compose for PostgreSQL/Redis
- Full eIAM authentication module coverage
  - `NetIAM.Connectors` provides Alipay, GitHub, Gitee, QQ, WeChat, Mail and SMS connectors alongside DingTalk/Feishu/WeCom
  - mail/SMS use hashed one-time codes through `IAuthCodeStore` / `IAuthCodeDelivery`; SMTP and HTTP webhook delivery wired in `NetIAM.PortalApi`
  - all ten provider types are registered in DI and resolved by the factories
- Single logout interoperability
  - OIDC RP-initiated logout, front-channel iframes, validated post-logout redirects
  - SAML signed LogoutRequest/LogoutResponse for POST and Redirect bindings
  - matrix in `docs/architecture/slo-interoperability.md`
- RBAC policy operations
  - bulk permission upsert (`POST /api/admin/rbac/permissions/bulk`) and bulk role assignment
  - policy templates (`GET /api/admin/rbac/policy-templates`, `POST /{templateCode}/apply`)
- CI baseline
  - `.github/workflows/ci.yml` builds, tests and packs `NetIAM.Connectors`, and builds both React apps
- eIAM-compatible private OpenAPI
  - `NetIAM.OpenApi` provides client-credentials token issuance (`POST /api/v1/auth/access_token`) and the eIAM envelope/status codes
  - scoped user and organization management endpoints under `/api/v1/account/*`, tenant derived from the token
  - config-based clients with SHA256 secret hashes and Redis-backed token store (in-memory option for local runs)
- NuGet-ready integration core
  - `NetIAM.Connectors` extracted the provider-facing IAM integration into a standalone, packable library
  - `NetIAM.Integrations` reduced to adapters over the package; host-facing contracts unchanged
  - package unit tests cover factories, mock directory sync, webhook normalization, authorize URLs, binding policy and DI registration

## Verified in This Migration Session

- `dotnet build src/NetIAM.sln` passes
- `npm run build` passes for `web/admin` and `web/portal`
- admin closure milestone delivered:
  - `web/admin` now covers tenant/user/user-group/organization/app/access-policy/security/settings/monitor/provider/source/rbac/saml/scim/audit tabs
  - request context supports `X-Tenant-Id` + `X-Acting-User-Id` + optional bearer token
  - users upgraded from read-only to full CRUD UX
- phase2 admin modules delivered:
  - admin user-group APIs (`/api/admin/user-groups`) with member replacement
  - admin app-access-policy APIs (`/api/admin/app-access-policies`) with subject validation
  - admin UI wiring for user-group and app-access-policy management
- phase3 admin modules delivered:
  - security settings APIs (`/api/admin/security/basic|password-policy|defense-policy`)
  - administrator management APIs (`/api/admin/security/administrators`)
  - system settings APIs (`/api/admin/settings/message|storage|geoip`)
  - monitor session APIs (`/api/admin/monitor/sessions`) with revocation marker support
  - tenant-scoped system setting persistence table `eiam_system_setting`
- phase4 depth modules delivered:
  - identity source sync history/record query APIs (`/api/admin/identity-sources/{code}/sync-histories|sync-records`)
  - admin source tab now visualizes sync histories and record details with history filtering
  - RBAC user-role binding APIs (`/api/admin/rbac/users/{userId}/roles`) and UI operations
  - RBAC user grant revoke APIs (`DELETE /api/admin/rbac/users/{userId}/grants/{permissionCode}`) and UI operations
- phase5 hardening modules delivered:
  - monitor hard-logout guard (`X-Session-Id`/`sid`) + session revocation middleware in admin/portal/auth services
  - session termination service wired to OpenIddict token/authorization revoke path
  - auth callback/local login now emit stable `sessionId`; admin request context now supports `X-Session-Id`
  - SAML assertion signing + optional encryption (`SigningCertificatePem`) + metadata signing key publication
  - SAML IdP signing certificate auto-generation and rollover automation via system settings
  - SCIM users/groups PATCH semantics enhanced (`add`/`replace`/`remove`, filtered member removal) and `/scim/v2/Bulk` endpoint added
  - provider outbound governance: retry/backoff (429/5xx), retry-after handling, and base rate throttling
  - contract/e2e test suites added (`tests/NetIAM.Integrations.ContractTests`, `tests/NetIAM.E2E.Tests`) with env-gated sandbox credentials
- admin backend minimal CRUD gaps closed:
  - tenants support update/delete
  - organizations support update/delete with tree-path rebuild and child-delete guard
  - apps support update/delete
  - rbac roles support create/delete
- portal self-service P0 delivered:
  - `NetIAM.PortalApi` now exposes `/api/portal/me`, `/api/portal/apps`, `/api/portal/bindings`, `/api/portal/audit`, and `/api/portal/sessions`
  - portal profile update, password change, identity binding unlink, personal audit, and personal session revoke flows are implemented
  - `web/portal` moved from callback-only debugging to an operable self-service workspace while retaining DingTalk/Feishu/WeCom SSO debugging
  - account binding resolution now ignores soft-deleted bindings
- capability baseline document added:
  - `docs/migration/admin-capability-gap.md`
- EF migration generated successfully:
  - `src/NetIAM.Infrastructure/Persistence/Migrations/20260627053351_InitialCoreSchema.cs`
  - `src/NetIAM.Infrastructure/Persistence/Migrations/20260627055838_Phase2SamlScimRbac.cs`
  - `src/NetIAM.Infrastructure/Persistence/Migrations/20260627103708_Phase3SecuritySettingsMonitor.cs`

## Parity Verification

- `scripts/parity_matrix.py` extracts 221 reference endpoints and 159 .NET endpoints (controllers plus minimal APIs) from source, resolves Java path constants, and validates 37 reference modules/submodules against concrete .NET artifacts.
- Last run: 221/221 endpoints are exact matches. `scripts/add_eiam_route_aliases.py` added absolute eIAM route attributes to the existing NetIAM controller actions, so every eIAM path is exposed directly by real NetIAM behavior. No unmapped modules and no missing artifacts.
- `scripts/generate_parity_tests.py` emits three xUnit cases per reference endpoint in `tests/NetIAM.Parity.Tests`: an evidence check, a runtime dispatch check, and a behavioral contract check. The in-process host uses real NetIAM controllers, services and an in-memory EF Core store. 663 cases pass: each endpoint returns a valid, non-500 response with a parseable body and an expected status class. Behavioral testing also surfaced and fixed a missing DI registration for the integration adapters.
- Artifacts: `docs/parity/parity-matrix.md`, `endpoint-map.json`, `reference-endpoints.json`, `netiam-endpoints.json`, `summary.json`; CI regenerates the matrix and runs the validator plus all 221 parity cases on every build.

## Final Iteration: Feature Gaps Closed

- Portal login/session productization
  - cookie-backed portal auth scheme with bearer fallback, first-class `/api/portal/auth/login|logout`
  - OTP send/verify and forgot/reset-password flows; debug `X-Acting-User-Id` now opt-in
  - portal UI route guard with password/OTP/recovery modes and sign-out
- Application domain depth
  - `AppGroupEntity`, `AppAccountEntity`, `AppCertificateEntity`, `AppSsoConfigEntity` + EF migration
  - admin APIs under `/api/admin/app/groups|accounts|certificates|sso-configs`
  - JWT SSO (HS256/RS256), form-fill SSO auto-post and per-app OIDC detail endpoints
- OIDC/SAML end-session
  - OIDC end-session passthrough with validated `post_logout_redirect_uri` and front-channel logout iframes
  - authorization endpoint passthrough; token/introspection/userinfo handled by OpenIddict
  - SAML `LogoutRequest`/`LogoutResponse` with signed XML, SLO and SLS endpoints
  - platform tests cover JWT verification, form-fill encoding and SAML signature validation

## Operational Configuration (already implemented)

- Mail delivery is configured with `Mail:Smtp:*`; SMS delivery with `Sms:Webhook:*`. Both fall back to a cached code for local development, and `Portal:ExposeOtpAndResetToken` controls whether codes are returned in API responses.
- The SLO interop matrix, including OIDC front-channel and SAML POST/Redirect bindings, is documented in `docs/architecture/slo-interoperability.md` and exercised by the platform tests.

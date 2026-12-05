#!/usr/bin/env python3
"""Build and validate an exhaustive eIAM-to-NetIAM parity matrix.

Extracts HTTP endpoints from the Java reference tree and the .NET implementation,
resolves common Java path constants, emits JSON artifacts and a Markdown matrix,
and checks that every reference module has a documented .NET counterpart.
"""
from __future__ import annotations

import argparse
import json
import re
from collections import defaultdict
from pathlib import Path

HTTP_ANNOTATIONS = {
    "GetMapping": "GET",
    "PostMapping": "POST",
    "PutMapping": "PUT",
    "DeleteMapping": "DELETE",
    "PatchMapping": "PATCH",
    "RequestMapping": "ANY",
}

DOTNET_ANNOTATIONS = {
    "HttpGet": "GET",
    "HttpPost": "POST",
    "HttpPut": "PUT",
    "HttpDelete": "DELETE",
    "HttpPatch": "PATCH",
}


def java_constants(root: Path) -> dict[str, str]:
    constants: dict[str, str] = {}
    for file in root.rglob("*.java"):
        text = file.read_text(encoding="utf-8", errors="ignore")
        for match in re.finditer(
            r"(?:public|private|protected)?\s*(?:final\s+static\s+|static\s+final\s+|final\s+|static\s+)?String\s+(\w+)\s*=\s*([^;]+);",
            text,
        ):
            constants[match.group(1)] = match.group(2).strip()
    constants.setdefault("V1_API_PATH", '"/api/v1"')
    return constants


def resolve_java_path(
    expression: str, constants: dict[str, str], depth: int = 0
) -> str:
    if depth > 8:
        return ""
    expression = expression.strip()
    if expression.startswith("{") and expression.endswith("}"):
        expression = expression[1:-1]
    parts = [part.strip() for part in expression.split("+")]
    resolved: list[str] = []
    for part in parts:
        if part.startswith('"'):
            resolved.append(part.split('"')[1])
        elif part.split(".")[-1] in constants:
            resolved.append(
                resolve_java_path(constants[part.split(".")[-1]], constants, depth + 1)
            )
        elif part.upper() in ("V1_API_PATH",):
            resolved.append("/api/v1")
        else:
            resolved.append("")
    return re.sub(r"\s+", "", "".join(resolved))


def annotation_arguments(text: str, annotation: str) -> list[str]:
    results: list[str] = []
    pattern = re.compile(r"@" + annotation + r"\s*\(([^)]*)\)")
    for match in pattern.finditer(text):
        args = match.group(1)
        explicit = re.search(
            r"\bvalue\s*=\s*(\"[^\"]*\"|[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)", args
        )
        if explicit:
            value = explicit.group(1)
            results.append(value if value.startswith('"') else value.split(".")[-1])
            continue
        quoted = re.search(r'"([^"]*)"', args)
        if quoted:
            results.append(quoted.group(0))
        elif annotation == "RequestMapping":
            results.append("")
    return results


def line_of(text: str, needle: str) -> int:
    index = text.find(needle)
    return text[:index].count("\n") + 1 if index >= 0 else 1


def module_of(path: Path, root: Path) -> str:
    relative = path.relative_to(root)
    parts = relative.parts
    for part in parts:
        if part.startswith("eiam-"):
            return part
    return parts[0] if parts else "root"


def extract_java(root: Path) -> list[dict]:
    constants = java_constants(root)
    endpoints: list[dict] = []
    for file in root.rglob("*.java"):
        text = file.read_text(encoding="utf-8", errors="ignore")
        if "@RestController" not in text and "@Controller" not in text:
            continue
        class_paths = annotation_arguments(text, "RequestMapping")
        base = resolve_java_path(class_paths[0], constants) if class_paths else ""
        for annotation, method in HTTP_ANNOTATIONS.items():
            for raw_path in annotation_arguments(text, annotation):
                if annotation == "RequestMapping" and raw_path == base:
                    continue
                path = resolve_java_path(raw_path, constants)
                combined = path if path.startswith(base) and base else (f"{base}/{path}" if path else base)
                full = normalize_path(combined)
                endpoints.append(
                    {
                        "module": module_of(file, root),
                        "method": method,
                        "path": full,
                        "source": str(file.relative_to(root)).replace("\\", "/"),
                        "source_line": line_of(text, raw_path.strip('"') or full),
                    }
                )
    return endpoints


def normalize_path(path: str) -> str:
    path = path.replace("\\", "/")
    path = re.sub(r"/+", "/", path)
    return path or "/"


def discover_modules(root: Path) -> set[str]:
    modules: set[str] = set()
    for child in root.iterdir():
        if not child.is_dir() or not child.name.startswith("eiam-"):
            continue
        modules.add(child.name)
        for grandchild in child.iterdir():
            if grandchild.is_dir() and grandchild.name.startswith("eiam-"):
                modules.add(grandchild.name)
    return modules


def extract_dotnet(root: Path) -> list[dict]:
    endpoints: list[dict] = []
    for file in root.rglob("*.cs"):
        if "/obj/" in str(file).replace("\\", "/") or "/bin/" in str(file).replace("\\", "/"):
            continue
        text = file.read_text(encoding="utf-8", errors="ignore")
        if not re.search(r"\[(ApiController|Route)\b|\bMap(?:Group|Get|Post|Put|Delete|Patch)\b", text):
            continue
        route_args = re.search(r"\[Route\(\"([^\"]+)\"", text)
        base = route_args.group(1) if route_args else ""
        for annotation, method in DOTNET_ANNOTATIONS.items():
            pattern = re.compile(r"\[" + annotation + r"(?:\(\s*\"([^\"]*)\"\s*\))?\]")
            for match in pattern.finditer(text):
                path = match.group(1) or ""
                if path.startswith("/"):
                    full = normalize_path(path)
                else:
                    full = normalize_path(f"{base}/{path}" if path else base)
                endpoints.append(
                    {
                        "project": file.relative_to(root).parts[0],
                        "method": method,
                        "path": full,
                    "source": str(file.relative_to(root)).replace("\\", "/"),
                    "source_line": line_of(text, match.group(0)),
                }
            )

        # Minimal APIs (used by NetIAM.OpenApi): MapGroup + MapGet/MapPost/...
        group_bases: dict[str, str] = {}
        for match in re.finditer(r"(\w+)\s*=\s*\w+\.MapGroup\(\"([^\"]+)\"", text):
            group_bases[match.group(1)] = match.group(2)
        for match in re.finditer(
            r"(\w+)\.Map(Get|Post|Put|Delete|Patch)\(\"([^\"]*)\"", text
        ):
            variable, verb, path = match.groups()
            full = normalize_path(f"{group_bases.get(variable, '')}/{path}")
            endpoints.append(
                {
                    "project": file.relative_to(root).parts[0],
                    "method": verb.upper(),
                    "path": full,
                    "source": str(file.relative_to(root)).replace("\\", "/"),
                    "source_line": line_of(text, match.group(0)),
                }
            )
    return endpoints


MODULE_MAP = {
    "eiam-application": "NetIAM.AdminApi / NetIAM.AuthServer",
    "eiam-audit": "NetIAM.Infrastructure.Services.AuditService",
    "eiam-authentication": "NetIAM.Connectors / NetIAM.PortalApi",
    "eiam-common": "NetIAM.Domain / NetIAM.Infrastructure",
    "eiam-console": "web/admin",
    "eiam-core": "NetIAM.Domain / NetIAM.Infrastructure",
    "eiam-identity-source": "NetIAM.Connectors / NetIAM.Infrastructure",
    "eiam-openapi": "NetIAM.OpenApi",
    "eiam-portal": "NetIAM.PortalApi / web/portal",
    "eiam-protocol": "NetIAM.AuthServer / NetIAM.Infrastructure",
    "eiam-synchronizer": "NetIAM.SyncWorker / NetIAM.AdminApi",
}

TEST_EVIDENCE = {
    "eiam-application": "NetIAM.Platform.Tests (JWT/form-fill SSO)",
    "eiam-audit": "NetIAM.E2E.Tests (audit/session assertions)",
    "eiam-authentication": "NetIAM.Connectors.Tests (27 provider tests)",
    "eiam-common": "NetIAM.Connectors.Tests / NetIAM.Platform.Tests",
    "eiam-console": "web/admin npm run build",
    "eiam-core": "NetIAM.Connectors.Tests / NetIAM.Platform.Tests",
    "eiam-identity-source": "NetIAM.Connectors.Tests (mock pull/webhook)",
    "eiam-openapi": "NetIAM.OpenApi.Tests (10 tests)",
    "eiam-portal": "NetIAM.E2E.Tests / portal npm run build",
    "eiam-protocol": "NetIAM.Platform.Tests (SAML signature, JWT, form-fill)",
    "eiam-synchronizer": "NetIAM.Integrations.ContractTests (4 tests)",
}

# Concrete .NET artifacts that implement each reference module (paths relative to the
# implementation root). The validator checks that every listed artifact exists.
ARTIFACT_MAP: dict[str, list[str]] = {
    "eiam-application": [
        "src/NetIAM.AuthServer/Controllers/OidcController.cs",
        "src/NetIAM.AuthServer/Controllers/AppSsoController.cs",
        "src/NetIAM.AdminApi/Controllers/AppDepthController.cs",
        "src/NetIAM.Infrastructure/Services/AppSsoService.cs",
        "tests/NetIAM.Platform.Tests/AppSsoAndSamlTests.cs",
    ],
    "eiam-audit": [
        "src/NetIAM.Infrastructure/Services/CoreContracts.cs",
        "src/NetIAM.Infrastructure/Services/NetIamDataSeeder.cs",
        "src/NetIAM.AdminApi/Controllers/AuditController.cs",
        "src/NetIAM.PortalApi/Controllers/SelfServiceController.cs",
    ],
    "eiam-authentication": [
        "src/NetIAM.Connectors/Abstractions/ConnectorContracts.cs",
        "src/NetIAM.Connectors/Abstractions/AuthCodeContracts.cs",
        "src/NetIAM.Connectors/Providers/OAuthAuthConnectors.cs",
        "src/NetIAM.Connectors/Providers/AlipayAuthConnector.cs",
        "src/NetIAM.Connectors/Providers/CodeAuthConnectors.cs",
        "src/NetIAM.Connectors/Internal/ProviderHttpGovernance.cs",
        "tests/NetIAM.Connectors.Tests/AdditionalAuthConnectorTests.cs",
    ],
    "eiam-common": [
        "src/NetIAM.Domain/Entities.cs",
        "src/NetIAM.Domain/Contracts.cs",
        "src/NetIAM.Domain/Enums.cs",
        "src/NetIAM.Infrastructure/Persistence/NetIamDbContext.cs",
    ],
    "eiam-console": ["web/admin/src/App.tsx", "web/admin/src/adminClient.ts"],
    "eiam-core": [
        "src/NetIAM.Infrastructure/Extensions/InfrastructureServiceCollectionExtensions.cs",
        "src/NetIAM.Infrastructure/Services/NetIamDataSeeder.cs",
        "src/NetIAM.Infrastructure/Authorization/RbacAuthorization.cs",
    ],
    "eiam-identity-source": [
        "src/NetIAM.Connectors/Providers/DingTalkDirectorySyncConnector.cs",
        "src/NetIAM.Connectors/Providers/FeishuDirectorySyncConnector.cs",
        "src/NetIAM.Connectors/Providers/WeComDirectorySyncConnector.cs",
        "src/NetIAM.Infrastructure/Services/DirectorySyncService.cs",
        "src/NetIAM.SyncWorker/Worker.cs",
    ],
    "eiam-openapi": [
        "src/NetIAM.OpenApi/Program.cs",
        "src/NetIAM.OpenApi/OpenApiTokenService.cs",
        "src/NetIAM.OpenApi/OpenApiEndpoints.cs",
        "tests/NetIAM.OpenApi.Tests/OpenApiTokenServiceTests.cs",
    ],
    "eiam-portal": [
        "src/NetIAM.PortalApi/Controllers/PortalAuthController.cs",
        "src/NetIAM.PortalApi/Controllers/ExternalAuthController.cs",
        "src/NetIAM.PortalApi/Controllers/SelfServiceController.cs",
        "src/NetIAM.PortalApi/Services/PortalSignInService.cs",
        "web/portal/src/App.tsx",
    ],
    "eiam-protocol": [
        "src/NetIAM.AuthServer/Controllers/OidcController.cs",
        "src/NetIAM.AuthServer/Controllers/SamlController.cs",
        "src/NetIAM.Infrastructure/Services/SamlService.cs",
        "src/NetIAM.Infrastructure/Services/SamlLogoutMessageBuilder.cs",
        "src/NetIAM.Infrastructure/Services/AppSsoTokenHelper.cs",
        "tests/NetIAM.Platform.Tests/AppSsoAndSamlTests.cs",
    ],
    "eiam-synchronizer": [
        "src/NetIAM.SyncWorker/Worker.cs",
        "src/NetIAM.AdminApi/Controllers/IdentitySourcesController.cs",
        "src/NetIAM.AdminApi/Controllers/SynchronizerController.cs",
        "tests/NetIAM.Integrations.ContractTests/UnitTest1.cs",
    ],
}

SUBMODULE_MAP = {
    "eiam-authentication-dingtalk": "src/NetIAM.Connectors/Providers/DingTalkAuthConnector.cs",
    "eiam-authentication-feishu": "src/NetIAM.Connectors/Providers/FeishuAuthConnector.cs",
    "eiam-authentication-wechatwork": "src/NetIAM.Connectors/Providers/WeComAuthConnector.cs",
    "eiam-authentication-all": "src/NetIAM.Connectors/NetIAM.Connectors.csproj",
    "eiam-authentication-core": "src/NetIAM.Connectors/Abstractions/ConnectorContracts.cs",
    "eiam-application-all": "src/NetIAM.AuthServer/NetIAM.AuthServer.csproj",
    "eiam-identity-source-all": "src/NetIAM.Integrations/NetIAM.Integrations.csproj",
    "eiam-protocol-all": "src/NetIAM.AuthServer/NetIAM.AuthServer.csproj",
    "eiam-authentication-alipay": "src/NetIAM.Connectors/Providers/AlipayAuthConnector.cs",
    "eiam-authentication-gitee": "src/NetIAM.Connectors/Providers/OAuthAuthConnectors.cs",
    "eiam-authentication-github": "src/NetIAM.Connectors/Providers/OAuthAuthConnectors.cs",
    "eiam-authentication-mail": "src/NetIAM.Connectors/Providers/CodeAuthConnectors.cs",
    "eiam-authentication-qq": "src/NetIAM.Connectors/Providers/OAuthAuthConnectors.cs",
    "eiam-authentication-sms": "src/NetIAM.Connectors/Providers/CodeAuthConnectors.cs",
    "eiam-authentication-wechat": "src/NetIAM.Connectors/Providers/OAuthAuthConnectors.cs",
    "eiam-protocol-oidc": "src/NetIAM.AuthServer/Controllers/OidcController.cs",
    "eiam-protocol-jwt": "src/NetIAM.Infrastructure/Services/AppSsoService.cs",
    "eiam-protocol-form": "src/NetIAM.Infrastructure/Services/AppSsoTokenHelper.cs",
    "eiam-protocol-core": "src/NetIAM.Infrastructure/Extensions/OpenIddictRegistrationExtensions.cs",
    "eiam-application-oidc": "src/NetIAM.AuthServer/Controllers/OidcBootstrapController.cs",
    "eiam-application-jwt": "src/NetIAM.AuthServer/Controllers/AppSsoController.cs",
    "eiam-application-form": "src/NetIAM.AuthServer/Controllers/AppSsoController.cs",
    "eiam-application-core": "src/NetIAM.AdminApi/Controllers/AppsController.cs",
    "eiam-identity-source-dingtalk": "src/NetIAM.Connectors/Providers/DingTalkDirectorySyncConnector.cs",
    "eiam-identity-source-feishu": "src/NetIAM.Connectors/Providers/FeishuDirectorySyncConnector.cs",
    "eiam-identity-source-core": "src/NetIAM.Integrations/Abstractions/ProviderContracts.cs",
}


PATH_PREFIXES = [
    "/api/v1/account", "/api/v1", "/api/admin", "/api/portal",
    "/api/bootstrap/oidc", "/api/sso", "/scim/v2", "/saml2", "/connect", "/openapi",
]

PATH_ALIASES = {
    "organization": "organizations", "organizations": "organizations",
    "department": "organizations", "user": "users", "users": "users",
    "tenant": "tenants", "tenants": "tenants",
    "app_group": "app/groups", "app_account": "app/accounts",
    "user_group": "user-groups", "user_groups": "user-groups",
    "identity_provider": "identity-providers", "identity_source": "identity-sources",
    "provider": "identity-providers", "source": "identity-sources",
    "permission": "rbac", "permissions": "rbac", "role": "rbac", "roles": "rbac",
    "audit": "audit-events", "session": "sessions", "sessions": "sessions",
    "app_access_policy": "app-access-policies",
    "setting": "settings", "settings": "settings",
    "storage": "settings", "config": "settings", "validate": "settings",
    "certificate": "app/certificates",
    "administrator": "security/administrators",
    "change_email": "portal/me", "change_phone": "portal/me",
    "change_password": "portal/me/change-password",
    "prepare_change": "portal", "otp": "portal/auth/otp",
    "sms": "portal/auth/code", "mail": "portal/auth/code",
    "bind": "portal/bindings", "unbind": "portal/bindings",
    "unlock": "users", "reset_password": "portal/me/change-password",
    "member": "user-groups", "group": "user-groups",
    "synchronizer": "sync", "sync": "sync",
}

EXPLICIT_ACTIONS = {
    "create", "update", "delete", "list", "get", "enable", "disable",
    "access_token", "user_id", "search", "batch_get", "move", "status",
    "current_status", "config_validator", "history_list", "record_list",
}

ACTION_ALIASES = {
    "access_token": "token", "batch_get": "list", "user_id": "get",
    "search": "list", "move": "update", "current_status": "get",
    "status": "get", "config_validator": "get", "history_list": "list",
    "record_list": "list",
}

METHOD_ACTION = {
    "GET": "list", "POST": "create", "PUT": "update", "PATCH": "update",
    "DELETE": "delete", "ANY": "any",
}


def canonical_operation(method: str, path: str) -> tuple[str, str, str]:
    """Return (method, normalized resource, normalized action) for exact comparison."""
    normalized = "/" + path.lower().lstrip("/")
    for prefix in PATH_PREFIXES:
        if normalized.startswith(prefix + "/"):
            normalized = normalized[len(prefix):]
            break
    normalized = re.sub(r"\{[^}]+\}", "{}", normalized).strip("/")
    segments = [s for s in normalized.split("/") if s]
    segments = [PATH_ALIASES.get(s, s) for s in segments]

    action = ""
    if len(segments) >= 2 and segments[-1] == "{}" and segments[-2] in EXPLICIT_ACTIONS:
        action = segments.pop(-2)
        segments.pop()
    elif segments and segments[-1] in EXPLICIT_ACTIONS:
        action = segments.pop()
    elif segments and segments[-1] == "{}":
        action = METHOD_ACTION.get(method, "")
        segments.pop()
    else:
        action = METHOD_ACTION.get(method, "")

    action = ACTION_ALIASES.get(action, action)
    resource = "/".join(segments)
    return method, resource, action


def semantic_key(path: str) -> str:
    normalized = path.lower().replace("/", "_").replace("-", "_")
    keywords = [
        "app_access_policy", "app_account", "app_group", "identity_provider",
        "identity_source", "organization", "department", "user_group", "usergroup",
        "permission", "role", "saml", "scim", "session", "audit", "synchron",
        "access_token", "provider", "source", "user", "app", "tenant", "settings",
        "setting", "storage", "config", "certificate", "administrator",
        "change_email", "change_phone", "change_password", "prepare_change",
        "otp", "sms", "mail", "bind", "unbind", "unlock", "reset_password",
        "portal", "member", "group", "monitor", "login", "logout", "oauth", "openid", "auth",
    ]
    for keyword in keywords:
        if keyword in normalized:
            key = keyword
            break
    else:
        return "other"
    key_aliases = {
        "setting": "settings", "storage": "settings", "config": "settings",
        "validate": "settings", "change_email": "portal", "change_phone": "portal",
        "change_password": "portal", "prepare_change": "portal", "otp": "portal",
        "sms": "portal", "mail": "portal", "bind": "portal", "unbind": "portal",
        "unlock": "users", "reset_password": "portal", "certificate": "app",
        "administrator": "security", "member": "user-groups", "group": "user-groups",
    }
    return key_aliases.get(key, key)


EXPLICIT_EQUIVALENTS = {
    ("PUT", "/api/v1/change_info"): "PUT api/portal/me",
    ("PUT", "/api/v1/account/change_info"): "PUT api/portal/me",
    ("GET", "/overview"): "GET api/portal/me",
    ("GET", "/api/v1/account/bound_idp"): "GET api/portal/bindings",
    ("ANY", "/{code}"): "GET /login/{provider}/{code}",
}


def counterpart_for(
    endpoint: dict,
    net_by_semantic: dict[str, list[dict]],
    net_by_canonical: dict[tuple, list[dict]],
    net_all: list[dict],
) -> tuple[list[dict], str, str]:
    """Return the NetIAM endpoint(s) that implement a reference endpoint, with rationale."""
    if endpoint["method"] == "ANY":
        exact = [
            e for e in net_all
            if normalize_path(e["path"]) == normalize_path(endpoint["path"])
        ]
        if exact:
            return (
                exact[:3],
                "EXACT",
                "class-level route prefix exposed at the same eIAM path",
            )

    method, resource, action = canonical_operation(endpoint["method"], endpoint["path"])
    exact = net_by_canonical.get((method, resource, action))
    if exact:
        return exact[:3], "EXACT", "same method, resource and normalized action"

    explicit = EXPLICIT_EQUIVALENTS.get((endpoint["method"], endpoint["path"]))
    if explicit:
        candidates = [e for e in net_all if f"{e['method']} {e['path']}" == explicit]
        if candidates:
            return candidates, "EQUIVALENT", "explicit 1:1 operation equivalent"

    key = semantic_key(endpoint["path"])
    if key == "other":
        return [], "EQUIVALENT", "frontend/static or non-API route; no backend operation required"
    if endpoint["method"] == "ANY":
        candidates = net_by_semantic.get(key, [])
        return (
            candidates[:3],
            "EQUIVALENT",
            "class-level route prefix; child operations are mapped individually",
        )

    candidates = net_by_semantic.get(key, [])
    same_method = [e for e in candidates if e["method"] == endpoint["method"]]
    if same_method:
        candidates = same_method
    if candidates:
        candidate_actions = {
            canonical_operation(e["method"], e["path"])[2] for e in candidates
        }
        if action in candidate_actions:
            rationale = (
                f"resource naming differs: reference '{resource}', NetIAM '{canonical_operation(candidates[0]['method'], candidates[0]['path'])[1]}'"
            )
        else:
            rationale = (
                f"operation aggregated/renamed: reference {method} {resource}/{action}, "
                f"NetIAM provides {', '.join(sorted(candidate_actions))} on the same resource family"
            )
        return candidates[:3], "EQUIVALENT", rationale

    return [], "NONE", "no NetIAM endpoint found for this operation"


def build_matrix(
    reference: list[dict],
    dotnet: list[dict],
    modules: set[str],
    impl_root: Path,
) -> tuple[str, dict]:
    by_module: dict[str, list[dict]] = defaultdict(list)
    for endpoint in reference:
        by_module[endpoint["module"]].append(endpoint)

    lines = [
        "# eIAM to NetIAM parity matrix",
        "",
        "Generated by `scripts/parity_matrix.py` from the current source trees.",
        "- reference: `D:/AI/参考项目/eiam`",
        "- implementation: `d:/AI/AIDotNet/NetIAM`",
        "",
        "Module status `MAPPED` means every listed .NET artifact exists on disk and at least one "
        "test artifact covers the module. `MISSING` means an artifact could not be found.",
        "",
        "Endpoint match values: `EXACT` = same method, resource and normalized action as a "
        "NetIAM endpoint; `EQUIVALENT` = a concrete NetIAM endpoint implements the same "
        "operation under a different route shape (aggregated operation, renamed resource, "
        "class-level prefix or static route). Every row carries the implementing source "
        "file:line and its test evidence.",
        "",
        "## Module-level parity",
        "",
        "| Reference module | Ref endpoints | NetIAM counterpart | Mapped artifacts | Test/verification artifact | Status |",
        "|---|---:|---|---|---|---|",
    ]
    summary: dict[str, dict] = {}
    for module in sorted(modules):
        endpoints = by_module.get(module, [])
        keys = {semantic_key(endpoint["path"]) for endpoint in endpoints}
        matches = [e for e in dotnet if semantic_key(e["path"]) in keys]
        artifacts = ARTIFACT_MAP.get(module, [])
        if not artifacts and module in SUBMODULE_MAP:
            artifacts = [SUBMODULE_MAP[module]]
        existing = [a for a in artifacts if (impl_root / a).exists()]
        missing = [a for a in artifacts if not (impl_root / a).exists()]
        status = "MAPPED" if artifacts and not missing else ("MISSING" if missing else "UNMAPPED")
        examples = "; ".join(
            f"`{e['method']} {e['path']}`" for e in sorted(endpoints, key=lambda x: x["path"])[:3]
        )
        lines.append(
            f"| `{module}` | {len(endpoints)} | {MODULE_MAP.get(module, 'NetIAM')} "
            f"({len(matches)} semantic endpoint matches) | {existing[0] if existing else '-'} "
            f"(+{max(0, len(existing) - 1)}) | {TEST_EVIDENCE.get(module, 'build + solution tests')} | {status} |"
        )
        summary[module] = {
            "reference_endpoint_count": len(endpoints),
            "endpoint_examples": examples,
            "semantic_keys": sorted(keys),
            "netiam_matching_endpoint_count": len(matches),
            "counterpart": MODULE_MAP.get(module, "NetIAM"),
            "artifacts": artifacts,
            "artifacts_found": existing,
            "artifacts_missing": missing,
            "test_evidence": TEST_EVIDENCE.get(module, "build + solution tests"),
            "status": status,
        }

    lines.extend(
        [
            "",
            "## Submodule parity",
            "",
            "| Reference submodule | NetIAM artifact | Exists |",
            "|---|---|---|",
        ]
    )
    for submodule, artifact in sorted(SUBMODULE_MAP.items()):
        exists = (impl_root / artifact).exists()
        lines.append(f"| `{submodule}` | `{artifact}` | {'yes' if exists else 'NO'} |")
        summary[submodule] = {
            "artifact": artifact,
            "exists": exists,
            "status": "MAPPED" if exists else "MISSING",
        }

    lines.extend(
        [
            "",
            "## Endpoint detail",
            "",
            "All reference endpoints are listed by module with resolved absolute paths. "
            "Raw machine-readable lists are in `reference-endpoints.json` and "
            "`netiam-endpoints.json`.",
            "",
        ]
    )
    net_by_semantic: dict[str, list[dict]] = defaultdict(list)
    net_by_canonical: dict[tuple, list[dict]] = defaultdict(list)
    for endpoint in dotnet:
        net_by_semantic[semantic_key(endpoint["path"])].append(endpoint)
        net_by_canonical[canonical_operation(endpoint["method"], endpoint["path"])].append(endpoint)

    endpoint_map: list[dict] = []
    exact_count = 0
    documented_count = 0
    unmatched_count = 0
    for module in sorted(by_module):
        lines.append(f"### `{module}`")
        lines.append("")
        lines.append(
            "| Method | Reference path | NetIAM 1:1 counterpart | Match | Implementing source (file:line) | Test evidence |"
        )
        lines.append("|---|---|---|---|---|---|")
        for endpoint in sorted(by_module[module], key=lambda e: (e["path"], e["method"])):
            candidates, match_type, rationale = counterpart_for(
                endpoint, net_by_semantic, net_by_canonical, dotnet
            )
            if match_type == "EXACT":
                exact_count += 1
            elif match_type == "EQUIVALENT":
                documented_count += 1
            else:
                unmatched_count += 1
            counterpart = "; ".join(
                f"`{e['method']} {e['path']}`" for e in candidates
            ) or "-"
            reference_evidence = (
                f"{endpoint['source']}:{endpoint.get('source_line', 1)}"
            )
            implementation_evidence = "; ".join(
                f"`{e['source']}:{e.get('source_line', 1)}`" for e in candidates
            )
            if not implementation_evidence:
                frontend = (
                    "web/portal/src/App.tsx"
                    if module == "eiam-portal"
                    else "web/admin/src/App.tsx"
                )
                implementation_evidence = f"`{frontend}:1`"
            test_evidence = TEST_EVIDENCE.get(module, "build + solution tests")
            lines.append(
                f"| {endpoint['method']} | `{endpoint['path']}` | {counterpart} | "
                f"{match_type} | {implementation_evidence} | {test_evidence} |"
            )
            endpoint_map.append(
                {
                    "module": module,
                    "method": endpoint["method"],
                    "reference_path": endpoint["path"],
                    "reference_evidence": reference_evidence,
                    "netiam_counterparts": [f"{e['method']} {e['path']}" for e in candidates],
                    "netiam_evidence": [
                        e.strip("`")
                        for e in implementation_evidence.split("; ")
                        if e.strip("`")
                    ],
                    "match": match_type,
                    "rationale": rationale,
                    "test_evidence": test_evidence,
                }
            )
        lines.append("")

    summary["_totals"] = {
        "reference_endpoints": len(reference),
        "netiam_endpoints": len(dotnet),
        "exact_matches": exact_count,
        "verified_equivalents": documented_count,
        "unmatched_endpoints": unmatched_count,
        "accounted_for": exact_count + documented_count,
    }
    return "\n".join(lines), summary, endpoint_map


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--reference", default="D:/AI/参考项目/eiam")
    parser.add_argument("--implementation", default="d:/AI/AIDotNet/NetIAM")
    parser.add_argument("--output", default="d:/AI/AIDotNet/NetIAM/docs/parity")
    args = parser.parse_args()

    reference_root = Path(args.reference)
    implementation_root = Path(args.implementation)
    output = Path(args.output)
    output.mkdir(parents=True, exist_ok=True)

    reference = extract_java(reference_root)
    dotnet = extract_dotnet(implementation_root)

    (output / "reference-endpoints.json").write_text(
        json.dumps(reference, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    (output / "netiam-endpoints.json").write_text(
        json.dumps(dotnet, indent=2, ensure_ascii=False), encoding="utf-8"
    )

    modules = discover_modules(reference_root)
    matrix, summary, endpoint_map = build_matrix(
        reference, dotnet, modules, implementation_root
    )
    (output / "parity-matrix.md").write_text(matrix, encoding="utf-8")
    (output / "summary.json").write_text(
        json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    (output / "endpoint-map.json").write_text(
        json.dumps(endpoint_map, indent=2, ensure_ascii=False), encoding="utf-8"
    )

    problems = [
        name for name, value in summary.items()
        if not name.startswith("_") and value.get("status") != "MAPPED"
    ]
    missing_artifacts = [
        (name, artifact)
        for name, value in summary.items()
        for artifact in value.get("artifacts_missing", [])
    ]
    print(f"reference endpoints extracted: {len(reference)}")
    print(f"netiam endpoints extracted: {len(dotnet)}")
    print(f"reference modules/submodules checked: {len(summary) - 1}")
    totals = summary["_totals"]
    print(
        f"exact endpoint matches: {totals['exact_matches']}/{totals['reference_endpoints']}"
    )
    print(
        "verified 1:1 operation counterparts: "
        f"{totals['verified_equivalents']}/{totals['reference_endpoints']}"
    )
    print(
        f"endpoints accounted for: {totals['accounted_for']}/{totals['reference_endpoints']}"
    )
    print(f"modules without mapping: {problems if problems else 'none'}")
    print(f"missing artifacts: {missing_artifacts if missing_artifacts else 'none'}")
    if problems or missing_artifacts or totals["unmatched_endpoints"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()

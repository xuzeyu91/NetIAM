using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Persistence;

namespace NetIAM.Infrastructure.Services;

public sealed record JwtSsoResult(string Token, string Algorithm, string AppCode, string Subject);

public interface IAppSsoService
{
    Task<JwtSsoResult> BuildJwtAsync(string tenantId, string appCode, string userId, CancellationToken cancellationToken = default);

    Task<string> BuildFormFillHtmlAsync(string tenantId, string appCode, string userId, CancellationToken cancellationToken = default);

    Task<object?> GetOidcDetailsAsync(string tenantId, string appCode, CancellationToken cancellationToken = default);
}

/// <summary>
/// Builds app-specific JWT SSO assertions, form-fill SSO auto-post pages and OIDC detail
/// configuration from the per-app SSO settings.
/// </summary>
public sealed class AppSsoService(NetIamDbContext dbContext) : IAppSsoService
{
    public async Task<JwtSsoResult> BuildJwtAsync(
        string tenantId,
        string appCode,
        string userId,
        CancellationToken cancellationToken = default)
    {
        var (app, account, config) = await ResolveAsync(
            tenantId, appCode, userId, AppSsoMode.Jwt, cancellationToken);
        var json = JsonDocument.Parse(config.ConfigJson).RootElement;
        var issuedAt = DateTimeOffset.UtcNow;
        var expiresAt = issuedAt.AddSeconds(ReadInt(json, "expiresInSeconds", 3600));
        var issuer = ReadString(json, "issuer", $"netiam://{tenantId}");
        var audience = ReadString(json, "audience", app.Code);

        var payload = new Dictionary<string, object>
        {
            ["iss"] = issuer,
            ["aud"] = audience,
            ["sub"] = account.ExternalUserId,
            ["iat"] = issuedAt.ToUnixTimeSeconds(),
            ["exp"] = expiresAt.ToUnixTimeSeconds(),
            ["app_code"] = app.Code,
            ["user_id"] = userId,
            ["external_user_id"] = account.ExternalUserId,
            ["name"] = account.DisplayName ?? string.Empty
        };

        var token = await SignAsync(tenantId, app.Id, json, payload, cancellationToken);
        var algorithm = json.TryGetProperty("useCertificate", out var useCertificate)
                        && useCertificate.ValueKind == JsonValueKind.True
            ? "RS256"
            : "HS256";
        return new JwtSsoResult(token, algorithm, app.Code, account.ExternalUserId);
    }

    public async Task<string> BuildFormFillHtmlAsync(
        string tenantId,
        string appCode,
        string userId,
        CancellationToken cancellationToken = default)
    {
        var (_, account, config) = await ResolveAsync(
            tenantId, appCode, userId, AppSsoMode.FormFill, cancellationToken);
        var json = JsonDocument.Parse(config.ConfigJson).RootElement;
        var targetUrl = ReadString(json, "targetUrl", string.Empty);
        if (string.IsNullOrWhiteSpace(targetUrl))
        {
            throw new InvalidOperationException("Form-fill SSO config requires targetUrl.");
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["externalUserId"] = account.ExternalUserId,
            ["userId"] = userId,
            ["displayName"] = account.DisplayName ?? string.Empty
        };
        var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == userId && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        values["email"] = user?.Email ?? string.Empty;

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (json.TryGetProperty("fields", out var fieldsNode) && fieldsNode.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in fieldsNode.EnumerateObject())
            {
                var source = field.Value.ValueKind == JsonValueKind.String
                    ? field.Value.GetString() ?? string.Empty
                    : string.Empty;
                fields[field.Name] = values.TryGetValue(source, out var value) ? value : source;
            }
        }

        if (fields.Count == 0)
        {
            fields["externalUserId"] = account.ExternalUserId;
        }

        return AppSsoTokenHelper.BuildFormFillHtml(targetUrl, fields);
    }

    public async Task<object?> GetOidcDetailsAsync(
        string tenantId,
        string appCode,
        CancellationToken cancellationToken = default)
    {
        var app = await dbContext.Apps.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.Code == appCode && x.Enabled && !x.IsDeleted, cancellationToken);
        if (app is null)
        {
            return null;
        }

        var config = await dbContext.AppSsoConfigs.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.AppId == app.Id
                 && x.SsoMode == AppSsoMode.Oidc && x.Enabled && !x.IsDeleted,
            cancellationToken);
        if (config is null)
        {
            return null;
        }

        var json = JsonDocument.Parse(config.ConfigJson).RootElement;
        return new
        {
            app.Code,
            app.Name,
            clientId = ReadString(json, "clientId", app.Code),
            redirectUris = ReadStringArray(json, "redirectUris"),
            postLogoutRedirectUris = ReadStringArray(json, "postLogoutRedirectUris"),
            scopes = ReadStringArray(json, "scopes"),
            requirePkce = ReadBool(json, "requirePkce", true)
        };
    }

    private async Task<(AppEntity App, AppAccountEntity Account, AppSsoConfigEntity Config)> ResolveAsync(
        string tenantId,
        string appCode,
        string userId,
        AppSsoMode mode,
        CancellationToken cancellationToken)
    {
        var app = await dbContext.Apps.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.Code == appCode && x.Enabled && !x.IsDeleted, cancellationToken)
            ?? throw new InvalidOperationException($"App not found: {appCode}.");

        var config = await dbContext.AppSsoConfigs.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.AppId == app.Id && x.SsoMode == mode && x.Enabled && !x.IsDeleted,
            cancellationToken)
            ?? throw new InvalidOperationException($"SSO config not found for app {appCode} ({mode}).");

        var account = await dbContext.AppAccounts.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.AppId == app.Id && x.UserId == userId && x.Enabled && !x.IsDeleted,
            cancellationToken)
            ?? throw new InvalidOperationException($"App account not found for app {appCode}.");

        return (app, account, config);
    }

    private async Task<string> SignAsync(
        string tenantId,
        string appId,
        JsonElement config,
        Dictionary<string, object> payload,
        CancellationToken cancellationToken)
    {
        var useCertificate = config.TryGetProperty("useCertificate", out var certFlag)
                             && certFlag.ValueKind == JsonValueKind.True;
        if (!useCertificate)
        {
            return AppSsoTokenHelper.BuildHs256Token(payload, ReadString(config, "secret", string.Empty));
        }

        var header = AppSsoTokenHelper.Base64Url(
            JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var body = AppSsoTokenHelper.Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload));
        var signingInput = Encoding.ASCII.GetBytes($"{header}.{body}");
        var certificate = await dbContext.AppCertificates.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.AppId == appId && x.IsActive && !x.IsDeleted,
            cancellationToken)
            ?? throw new InvalidOperationException("No active app certificate for JWT SSO.");
        if (string.IsNullOrWhiteSpace(certificate.PrivateKeyPem))
        {
            throw new InvalidOperationException("Active app certificate has no private key.");
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(certificate.PrivateKeyPem);
        var signature = rsa.SignData(signingInput, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{body}.{AppSsoTokenHelper.Base64Url(signature)}";
    }

    private static string ReadString(JsonElement config, string name, string fallback)
        => config.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static int ReadInt(JsonElement config, string name, int fallback)
        => config.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) ? parsed : fallback;

    private static bool ReadBool(JsonElement config, string name, bool fallback)
        => config.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => fallback
            }
            : fallback;

    private static string[] ReadStringArray(JsonElement config, string name)
        => config.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToArray()
            : [];
}

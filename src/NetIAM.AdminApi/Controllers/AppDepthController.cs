using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Authorization;
using NetIAM.Infrastructure.Identity;
using NetIAM.Infrastructure.Persistence;
using NetIAM.Infrastructure.Services;

namespace NetIAM.AdminApi.Controllers;

/// <summary>
/// Application depth APIs: groups, accounts, certificates and per-app SSO configuration.
/// </summary>
[ApiController]
[Route("api/admin/app")]
public sealed class AppDepthController(
    NetIamDbContext dbContext,
    UserManager<NetIamIdentityUser> userManager,
    ITenantContextAccessor tenantContextAccessor,
    IAuditService auditService) : ControllerBase
{
    public sealed record GroupRequest(string Code, string Name, string? ParentId, string? Description);
    public sealed record AccountRequest(string AppId, string UserId, string ExternalUserId, string? DisplayName, bool Enabled = true);
    public sealed record CertificateRequest(string AppId, string Name, string CertificatePem, string? PrivateKeyPem);
    public sealed record SsoConfigRequest(AppSsoMode SsoMode, string ConfigJson, bool Enabled = true);

    // ---- groups ----

    [HttpGet("groups")]
    [RequirePermission("app.read")]
[HttpGet("/api/v1/app/group_list")]
    public async Task<IActionResult> ListGroups(CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var groups = await dbContext.AppGroups.AsNoTracking()
            .Where(x => x.TenantId == tenantId && !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Code, x.Name, x.ParentId, x.Description })
            .ToListAsync(cancellationToken);
        return Ok(groups);
    }

    [HttpPost("groups")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> CreateGroup([FromBody] GroupRequest request, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        if (!ValidateGroupRequest(request, out var error))
        {
            return BadRequest(error);
        }

        if (await dbContext.AppGroups.AnyAsync(
                x => x.TenantId == tenantId && x.Code == request.Code && !x.IsDeleted, cancellationToken))
        {
            return Conflict($"App group already exists: {request.Code}.");
        }

        if (!string.IsNullOrWhiteSpace(request.ParentId)
            && !await dbContext.AppGroups.AnyAsync(
                x => x.TenantId == tenantId && x.Id == request.ParentId && !x.IsDeleted, cancellationToken))
        {
            return NotFound("Parent app group not found.");
        }

        var group = new AppGroupEntity
        {
            TenantId = tenantId,
            Code = request.Code.Trim(),
            Name = request.Name.Trim(),
            ParentId = string.IsNullOrWhiteSpace(request.ParentId) ? null : request.ParentId,
            Description = request.Description,
            CreateBy = User.Identity?.Name
        };
        dbContext.AppGroups.Add(group);
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-group.created", $"App group {group.Code} created.", cancellationToken);
        return Ok(new { group.Id, group.Code, group.Name });
    }

    [HttpPut("groups/{id}")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> UpdateGroup(string id, [FromBody] GroupRequest request, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var group = await dbContext.AppGroups.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (group is null)
        {
            return NotFound();
        }

        if (!ValidateGroupRequest(request, out var error))
        {
            return BadRequest(error);
        }

        if (string.Equals(id, request.ParentId, StringComparison.Ordinal))
        {
            return BadRequest("An app group cannot be its own parent.");
        }

        group.Code = request.Code.Trim();
        group.Name = request.Name.Trim();
        group.ParentId = string.IsNullOrWhiteSpace(request.ParentId) ? null : request.ParentId;
        group.Description = request.Description;
        group.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-group.updated", $"App group {group.Code} updated.", cancellationToken);
        return Ok(new { group.Id, group.Code, group.Name });
    }

    [HttpDelete("groups/{id}")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> DeleteGroup(string id, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var group = await dbContext.AppGroups.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (group is null)
        {
            return NotFound();
        }

        if (await dbContext.AppGroups.AnyAsync(
                x => x.TenantId == tenantId && x.ParentId == id && !x.IsDeleted, cancellationToken))
        {
            return BadRequest("Delete child app groups first.");
        }

        group.IsDeleted = true;
        group.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-group.deleted", $"App group {group.Code} deleted.", cancellationToken);
        return NoContent();
    }

    // ---- accounts ----

    [HttpGet("accounts")]
    [RequirePermission("app.read")]
[HttpGet("/api/v1/account/app/account")]
[HttpGet("/api/v1/account/app/account/list")]
    public async Task<IActionResult> ListAccounts([FromQuery] string? appId, [FromQuery] string? userId, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var query = dbContext.AppAccounts.AsNoTracking()
            .Where(x => x.TenantId == tenantId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(appId))
        {
            query = query.Where(x => x.AppId == appId);
        }

        if (!string.IsNullOrWhiteSpace(userId))
        {
            query = query.Where(x => x.UserId == userId);
        }

        var accounts = await query.OrderBy(x => x.ExternalUserId).ToListAsync(cancellationToken);
        return Ok(accounts);
    }

    [HttpPost("accounts")]
    [RequirePermission("app.write")]
[HttpPost("/api/v1/account/app/account/create")]
    public async Task<IActionResult> CreateAccount([FromBody] AccountRequest request, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var validation = await ValidateAccountAsync(tenantId, request, cancellationToken);
        if (!validation.Valid)
        {
            return BadRequest(validation.Error);
        }

        if (await dbContext.AppAccounts.AnyAsync(
                x => x.TenantId == tenantId && x.AppId == request.AppId
                     && x.ExternalUserId == request.ExternalUserId && !x.IsDeleted, cancellationToken))
        {
            return Conflict($"App account already exists: {request.ExternalUserId}.");
        }

        var account = new AppAccountEntity
        {
            TenantId = tenantId,
            AppId = request.AppId,
            UserId = request.UserId,
            ExternalUserId = request.ExternalUserId.Trim(),
            DisplayName = request.DisplayName,
            Enabled = request.Enabled,
            CreateBy = User.Identity?.Name
        };
        dbContext.AppAccounts.Add(account);
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-account.created", $"App account {account.ExternalUserId} created.", cancellationToken);
        return Ok(account);
    }

    [HttpPut("accounts/{id}")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> UpdateAccount(string id, [FromBody] AccountRequest request, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var account = await dbContext.AppAccounts.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (account is null)
        {
            return NotFound();
        }

        var validation = await ValidateAccountAsync(tenantId, request, cancellationToken);
        if (!validation.Valid)
        {
            return BadRequest(validation.Error);
        }

        account.AppId = request.AppId;
        account.UserId = request.UserId;
        account.ExternalUserId = request.ExternalUserId.Trim();
        account.DisplayName = request.DisplayName;
        account.Enabled = request.Enabled;
        account.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-account.updated", $"App account {account.ExternalUserId} updated.", cancellationToken);
        return Ok(account);
    }

    [HttpDelete("accounts/{id}")]
    [RequirePermission("app.write")]
[HttpDelete("/api/v1/account/app/account/delete/{id}")]
    public async Task<IActionResult> DeleteAccount(string id, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var account = await dbContext.AppAccounts.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (account is null)
        {
            return NotFound();
        }

        account.IsDeleted = true;
        account.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-account.deleted", $"App account {account.ExternalUserId} deleted.", cancellationToken);
        return NoContent();
    }

    // ---- certificates ----

    [HttpGet("certificates")]
    [RequirePermission("app.read")]
    public async Task<IActionResult> ListCertificates([FromQuery] string? appId, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var query = dbContext.AppCertificates.AsNoTracking()
            .Where(x => x.TenantId == tenantId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(appId))
        {
            query = query.Where(x => x.AppId == appId);
        }

        return Ok(await query.OrderByDescending(x => x.IsActive).ThenBy(x => x.Name).ToListAsync(cancellationToken));
    }

    [HttpPost("certificates")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> CreateCertificate([FromBody] CertificateRequest request, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        if (!await dbContext.Apps.AnyAsync(x => x.TenantId == tenantId && x.Id == request.AppId && !x.IsDeleted, cancellationToken))
        {
            return NotFound("App not found.");
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509Certificate2.CreateFromPem(request.CertificatePem, request.PrivateKeyPem);
        }
        catch (Exception ex)
        {
            return BadRequest($"Invalid certificate PEM: {ex.Message}");
        }

        using (certificate)
        {
            var entity = new AppCertificateEntity
            {
                TenantId = tenantId,
                AppId = request.AppId,
                Name = request.Name,
                CertificatePem = request.CertificatePem,
                PrivateKeyPem = request.PrivateKeyPem,
                Thumbprint = certificate.Thumbprint,
                NotBefore = certificate.NotBefore.ToUniversalTime(),
                NotAfter = certificate.NotAfter.ToUniversalTime(),
                IsActive = false,
                CreateBy = User.Identity?.Name
            };
            dbContext.AppCertificates.Add(entity);
            await dbContext.SaveChangesAsync(cancellationToken);
            await AuditAsync("admin.app-certificate.created", $"App certificate {entity.Name} created.", cancellationToken);
            return Ok(entity);
        }
    }

    [HttpPost("certificates/{id}/activate")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> ActivateCertificate(string id, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var certificate = await dbContext.AppCertificates.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (certificate is null)
        {
            return NotFound();
        }

        if (certificate.NotAfter < DateTimeOffset.UtcNow || certificate.NotBefore > DateTimeOffset.UtcNow)
        {
            return BadRequest("Certificate is outside its validity window.");
        }

        var activeCertificates = await dbContext.AppCertificates
            .Where(x => x.TenantId == tenantId && x.AppId == certificate.AppId && x.IsActive && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        foreach (var active in activeCertificates)
        {
            active.IsActive = false;
            active.UpdateTime = DateTimeOffset.UtcNow;
        }

        certificate.IsActive = true;
        certificate.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-certificate.activated", $"App certificate {certificate.Name} activated.", cancellationToken);
        return Ok(new { certificate.Id, certificate.AppId, certificate.Thumbprint });
    }

    [HttpDelete("certificates/{id}")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> DeleteCertificate(string id, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var certificate = await dbContext.AppCertificates.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (certificate is null)
        {
            return NotFound();
        }

        certificate.IsDeleted = true;
        certificate.IsActive = false;
        certificate.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-certificate.deleted", $"App certificate {certificate.Name} deleted.", cancellationToken);
        return NoContent();
    }

    // ---- SSO configuration ----

    [HttpGet("sso-configs")]
    [RequirePermission("app.read")]
    public async Task<IActionResult> ListSsoConfigs([FromQuery] string? appId, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var query = dbContext.AppSsoConfigs.AsNoTracking()
            .Where(x => x.TenantId == tenantId && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(appId))
        {
            query = query.Where(x => x.AppId == appId);
        }

        return Ok(await query.ToListAsync(cancellationToken));
    }

    [HttpPut("sso-configs")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> SaveSsoConfig([FromBody] SsoConfigRequest request, [FromQuery] string appId, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        if (!await dbContext.Apps.AnyAsync(x => x.TenantId == tenantId && x.Id == appId && !x.IsDeleted, cancellationToken))
        {
            return NotFound("App not found.");
        }

        try
        {
            using var document = JsonDocument.Parse(request.ConfigJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return BadRequest("ConfigJson must be a JSON object.");
            }
        }
        catch (JsonException)
        {
            return BadRequest("ConfigJson must be valid JSON.");
        }

        var config = await dbContext.AppSsoConfigs.FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.AppId == appId && x.SsoMode == request.SsoMode && !x.IsDeleted,
            cancellationToken);
        if (config is null)
        {
            config = new AppSsoConfigEntity
            {
                TenantId = tenantId,
                AppId = appId,
                SsoMode = request.SsoMode,
                CreateBy = User.Identity?.Name
            };
            dbContext.AppSsoConfigs.Add(config);
        }

        config.ConfigJson = request.ConfigJson;
        config.Enabled = request.Enabled;
        config.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        await AuditAsync("admin.app-sso-config.saved", $"SSO config {request.SsoMode} saved for app {appId}.", cancellationToken);
        return Ok(config);
    }

    [HttpDelete("sso-configs/{id}")]
    [RequirePermission("app.write")]
    public async Task<IActionResult> DeleteSsoConfig(string id, CancellationToken cancellationToken)
    {
        var tenantId = TenantId();
        var config = await dbContext.AppSsoConfigs.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);
        if (config is null)
        {
            return NotFound();
        }

        config.IsDeleted = true;
        config.UpdateTime = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private string TenantId() => tenantContextAccessor.GetTenantId();

    private async Task AuditAsync(string eventType, string content, CancellationToken cancellationToken)
        => await auditService.WriteAsync(
            new AuditWriteRequest(TenantId(), eventType, content, RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

    private static bool ValidateGroupRequest(GroupRequest request, out string? error)
    {
        error = string.IsNullOrWhiteSpace(request.Code) ? "Code is required."
            : string.IsNullOrWhiteSpace(request.Name) ? "Name is required." : null;
        return error is null;
    }

    private async Task<(bool Valid, string? Error)> ValidateAccountAsync(
        string tenantId,
        AccountRequest request,
        CancellationToken cancellationToken)
    {
        var error = string.IsNullOrWhiteSpace(request.AppId) ? "AppId is required."
            : string.IsNullOrWhiteSpace(request.UserId) ? "UserId is required."
            : string.IsNullOrWhiteSpace(request.ExternalUserId) ? "ExternalUserId is required." : null;
        if (error is not null)
        {
            return (false, error);
        }

        if (!await dbContext.Apps.AnyAsync(x => x.TenantId == tenantId && x.Id == request.AppId && !x.IsDeleted, cancellationToken))
        {
            return (false, "App not found.");
        }

        if (!await userManager.Users.AnyAsync(x => x.TenantId == tenantId && x.Id == request.UserId && !x.IsDeleted, cancellationToken))
        {
            return (false, "User not found.");
        }

        return (true, null);
    }
}

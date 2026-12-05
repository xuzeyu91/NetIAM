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

[ApiController]
[Route("api/admin/rbac")]
public sealed class RbacController(
    IRbacService rbacService,
    RoleManager<IdentityRole> roleManager,
    UserManager<NetIamIdentityUser> userManager,
    NetIamDbContext dbContext,
    ITenantContextAccessor tenantContextAccessor,
    IAuditService auditService) : ControllerBase
{
    public sealed record CreatePermissionRequest(
        string Code,
        string Name,
        string Resource,
        string Action,
        string? Description = null);

    public sealed record CreateRoleRequest(string Name);

    public sealed record UserGrantRequest(string PermissionCode, PermissionGrantEffect Effect);

    public sealed record BulkPermissionsRequest(IReadOnlyList<CreatePermissionRequest> Permissions);

    public sealed record BulkRolePermissionsRequest(IReadOnlyList<string> PermissionCodes);

    public sealed record ApplyPolicyTemplateRequest(string RoleName);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<PermissionDefinition>> PolicyTemplates =
        new Dictionary<string, IReadOnlyList<PermissionDefinition>>
        {
            ["user-admin"] =
            [
                new("user.read", "View users", "user", "read"),
                new("user.write", "Manage users", "user", "write"),
                new("organization.read", "View organizations", "organization", "read"),
                new("organization.write", "Manage organizations", "organization", "write"),
                new("rbac.read", "View RBAC", "rbac", "read"),
                new("rbac.write", "Manage RBAC", "rbac", "write")
            ],
            ["auditor"] =
            [
                new("user.read", "View users", "user", "read"),
                new("organization.read", "View organizations", "organization", "read"),
                new("audit.read", "View audit events", "audit", "read"),
                new("rbac.read", "View RBAC", "rbac", "read")
            ],
            ["app-operator"] =
            [
                new("app.read", "View apps", "app", "read"),
                new("app.write", "Manage apps", "app", "write"),
                new("provider.read", "View identity providers", "provider", "read"),
                new("provider.write", "Manage identity providers", "provider", "write"),
                new("source.read", "View identity sources", "source", "read"),
                new("source.write", "Manage identity sources", "source", "write")
            ]
        };

    [HttpGet("permissions")]
    [RequirePermission("rbac.read")]
    public async Task<IActionResult> ListPermissions(CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var permissions = await rbacService.ListPermissionsAsync(tenantId, cancellationToken);
        return Ok(permissions);
    }

    [HttpPost("permissions")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> CreatePermission([FromBody] CreatePermissionRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var permission = await rbacService.EnsurePermissionAsync(
            tenantId,
            new PermissionDefinition(request.Code, request.Name, request.Resource, request.Action, request.Description),
            cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(tenantId, "admin.rbac.permission.created", $"Permission {request.Code} upserted."),
            cancellationToken);

        return Ok(permission);
    }

    [HttpPost("permissions/bulk")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> CreatePermissionsBulk(
        [FromBody] BulkPermissionsRequest request,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var permissions = new List<PermissionEntity>();
        foreach (var item in request.Permissions)
        {
            permissions.Add(await rbacService.EnsurePermissionAsync(
                tenantId,
                new PermissionDefinition(item.Code, item.Name, item.Resource, item.Action, item.Description),
                cancellationToken));
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.permissions.bulk-created",
                $"{permissions.Count} permissions upserted in bulk."),
            cancellationToken);

        return Ok(permissions);
    }

    [HttpGet("policy-templates")]
    [RequirePermission("rbac.read")]
    public IActionResult ListPolicyTemplates()
    {
        return Ok(PolicyTemplates.Select(x => new
        {
            code = x.Key,
            permissions = x.Value.Select(p => p.Code).ToArray()
        }));
    }

    [HttpPost("policy-templates/{templateCode}/apply")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> ApplyPolicyTemplate(
        string templateCode,
        [FromBody] ApplyPolicyTemplateRequest request,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (!PolicyTemplates.TryGetValue(templateCode, out var definitions))
        {
            return NotFound($"Policy template not found: {templateCode}.");
        }

        if (!await roleManager.RoleExistsAsync(request.RoleName))
        {
            return NotFound($"Role not found: {request.RoleName}.");
        }

        foreach (var definition in definitions)
        {
            await rbacService.EnsurePermissionAsync(tenantId, definition, cancellationToken);
            await rbacService.AssignPermissionToRoleAsync(
                tenantId,
                request.RoleName,
                definition.Code,
                cancellationToken);
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.policy-template.applied",
                $"Policy template {templateCode} applied to role {request.RoleName}."),
            cancellationToken);

        return Ok(new { templateCode, request.RoleName, permissions = definitions.Select(x => x.Code).ToArray() });
    }

    [HttpGet("roles")]
    [RequirePermission("rbac.read")]
    public IActionResult ListRoles()
    {
        var roles = roleManager.Roles
            .Select(x => new { x.Id, x.Name })
            .OrderBy(x => x.Name)
            .ToList();
        return Ok(roles);
    }

    [HttpPost("roles")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest("Role name is required.");
        }

        if (await roleManager.RoleExistsAsync(request.Name))
        {
            return Conflict($"Role already exists: {request.Name}.");
        }

        var result = await roleManager.CreateAsync(new IdentityRole(request.Name));
        if (!result.Succeeded)
        {
            return BadRequest(result.Errors.Select(x => x.Description));
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.role.created",
                $"Role {request.Name} created."),
            cancellationToken);

        var role = await roleManager.FindByNameAsync(request.Name);
        return Ok(new { role?.Id, role?.Name });
    }

    [HttpDelete("roles/{roleName}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> DeleteRole(string roleName, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (string.Equals(roleName, "Administrator", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Administrator role cannot be deleted.");
        }

        var role = await roleManager.FindByNameAsync(roleName);
        if (role is null)
        {
            return NotFound();
        }

        var rolePermissions = await dbContext.RolePermissions
            .Where(x => x.TenantId == tenantId && x.RoleId == role.Id && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        foreach (var rolePermission in rolePermissions)
        {
            rolePermission.IsDeleted = true;
            rolePermission.UpdateTime = DateTimeOffset.UtcNow;
        }

        var result = await roleManager.DeleteAsync(role);
        if (!result.Succeeded)
        {
            return BadRequest(result.Errors.Select(x => x.Description));
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.role.deleted",
                $"Role {roleName} deleted."),
            cancellationToken);

        return NoContent();
    }

    [HttpPost("roles/{roleName}/permissions/{permissionCode}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> AssignRolePermission(
        string roleName,
        string permissionCode,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        await rbacService.AssignPermissionToRoleAsync(tenantId, roleName, permissionCode, cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.role-permission.assigned",
                $"Role {roleName} assigned permission {permissionCode}."),
            cancellationToken);

        return Ok(new { roleName, permissionCode });
    }

    [HttpPost("roles/{roleName}/permissions/bulk")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> AssignRolePermissionsBulk(
        string roleName,
        [FromBody] BulkRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (!await roleManager.RoleExistsAsync(roleName))
        {
            return NotFound($"Role not found: {roleName}.");
        }

        foreach (var permissionCode in request.PermissionCodes)
        {
            await rbacService.AssignPermissionToRoleAsync(tenantId, roleName, permissionCode, cancellationToken);
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.role-permissions.bulk-assigned",
                $"{request.PermissionCodes.Count} permissions assigned to role {roleName}."),
            cancellationToken);

        return Ok(new { roleName, permissions = request.PermissionCodes });
    }

    [HttpDelete("roles/{roleName}/permissions/{permissionCode}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> RemoveRolePermission(
        string roleName,
        string permissionCode,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        await rbacService.RemovePermissionFromRoleAsync(tenantId, roleName, permissionCode, cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.role-permission.removed",
                $"Role {roleName} removed permission {permissionCode}."),
            cancellationToken);

        return NoContent();
    }

    [HttpGet("users/{userId}/permissions")]
    [RequirePermission("rbac.read")]
    public async Task<IActionResult> GetUserPermissions(string userId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var permissions = await rbacService.GetEffectivePermissionCodesAsync(tenantId, userId, cancellationToken);
        return Ok(new { userId, permissions });
    }

    [HttpGet("users/{userId}/roles")]
    [RequirePermission("rbac.read")]
    public async Task<IActionResult> GetUserRoles(string userId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await userManager.Users
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == userId && !x.IsDeleted, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var roles = await userManager.GetRolesAsync(user);
        return Ok(new { userId, roles });
    }

    [HttpPost("users/{userId}/roles/{roleName}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> AssignUserRole(
        string userId,
        string roleName,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await userManager.Users
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == userId && !x.IsDeleted, cancellationToken);
        if (user is null)
        {
            return NotFound("User not found.");
        }

        if (!await roleManager.RoleExistsAsync(roleName))
        {
            return NotFound($"Role not found: {roleName}.");
        }

        if (!await userManager.IsInRoleAsync(user, roleName))
        {
            var assignResult = await userManager.AddToRoleAsync(user, roleName);
            if (!assignResult.Succeeded)
            {
                return BadRequest(assignResult.Errors.Select(x => x.Description));
            }
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.user-role.assigned",
                $"User {userId} assigned role {roleName}."),
            cancellationToken);

        return Ok(new { userId, roleName });
    }

    [HttpDelete("users/{userId}/roles/{roleName}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> RemoveUserRole(
        string userId,
        string roleName,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await userManager.Users
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Id == userId && !x.IsDeleted, cancellationToken);
        if (user is null)
        {
            return NotFound("User not found.");
        }

        if (!await roleManager.RoleExistsAsync(roleName))
        {
            return NotFound($"Role not found: {roleName}.");
        }

        var isInRole = await userManager.IsInRoleAsync(user, roleName);
        if (isInRole && string.Equals(roleName, "Administrator", StringComparison.OrdinalIgnoreCase))
        {
            var tenantAdminCount = await CountTenantAdministratorsAsync(tenantId, cancellationToken);
            if (tenantAdminCount <= 1)
            {
                return BadRequest("At least one administrator must remain.");
            }
        }

        if (isInRole)
        {
            var removeResult = await userManager.RemoveFromRoleAsync(user, roleName);
            if (!removeResult.Succeeded)
            {
                return BadRequest(removeResult.Errors.Select(x => x.Description));
            }
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.user-role.removed",
                $"User {userId} removed role {roleName}."),
            cancellationToken);

        return NoContent();
    }

    [HttpPost("users/{userId}/grants")]
    [RequirePermission("rbac.write")]
[HttpPost("/api/v1/account/user/otp")]
    public async Task<IActionResult> GrantUserPermission(
        string userId,
        [FromBody] UserGrantRequest request,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        await rbacService.GrantUserPermissionAsync(tenantId, userId, request.PermissionCode, request.Effect, cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.user-grant.created",
                $"User {userId} grant {request.Effect} on {request.PermissionCode}."),
            cancellationToken);

        return Ok(new { userId, request.PermissionCode, effect = request.Effect.ToString() });
    }

    [HttpGet("users/{userId}/grants")]
    [RequirePermission("rbac.read")]
[HttpGet("/api/v1/account/user")]
[HttpGet("/api/v1/account/user/get/{id}")]
[HttpGet("/api/v1/account/user/idp_bind")]
[HttpGet("/api/v1/account/user/notin_group_list")]
[HttpGet("/api/v1/account/user/param_check")]
[HttpGet("/api/v1/account/user/user_id")]
    public async Task<IActionResult> ListUserGrants(string userId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var userExists = await userManager.Users.AnyAsync(
            x => x.TenantId == tenantId && x.Id == userId && !x.IsDeleted,
            cancellationToken);
        if (!userExists)
        {
            return NotFound("User not found.");
        }

        var grants = await dbContext.UserPermissionGrants
            .Where(x => x.TenantId == tenantId && x.UserId == userId && !x.IsDeleted)
            .Join(
                dbContext.Permissions.Where(x => x.TenantId == tenantId && !x.IsDeleted),
                grant => grant.PermissionId,
                permission => permission.Id,
                (grant, permission) => new
                {
                    grant.Id,
                    permission.Code,
                    grant.Effect,
                    grant.CreateTime,
                    grant.UpdateTime
                })
            .OrderByDescending(x => x.UpdateTime)
            .ThenByDescending(x => x.CreateTime)
            .ToListAsync(cancellationToken);

        return Ok(grants);
    }

    [HttpDelete("users/{userId}/grants/{permissionCode}")]
    [RequirePermission("rbac.write")]
    public async Task<IActionResult> RevokeUserPermissionGrant(
        string userId,
        string permissionCode,
        [FromQuery] PermissionGrantEffect? effect = null,
        CancellationToken cancellationToken = default)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var userExists = await userManager.Users.AnyAsync(
            x => x.TenantId == tenantId && x.Id == userId && !x.IsDeleted,
            cancellationToken);
        if (!userExists)
        {
            return NotFound("User not found.");
        }

        var permission = await dbContext.Permissions
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Code == permissionCode && !x.IsDeleted, cancellationToken);
        if (permission is null)
        {
            return NotFound($"Permission not found: {permissionCode}.");
        }

        var query = dbContext.UserPermissionGrants
            .Where(x => x.TenantId == tenantId
                        && x.UserId == userId
                        && x.PermissionId == permission.Id
                        && !x.IsDeleted);
        if (effect.HasValue)
        {
            query = query.Where(x => x.Effect == effect.Value);
        }

        var targets = await query.ToListAsync(cancellationToken);
        if (targets.Count == 0)
        {
            return NotFound("No matching permission grant found.");
        }

        foreach (var target in targets)
        {
            target.IsDeleted = true;
            target.UpdateTime = DateTimeOffset.UtcNow;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "admin.rbac.user-grant.revoked",
                $"User {userId} grant revoked on {permissionCode}."),
            cancellationToken);

        return NoContent();
    }

    private async Task<int> CountTenantAdministratorsAsync(string tenantId, CancellationToken cancellationToken)
    {
        var adminRole = await roleManager.FindByNameAsync("Administrator");
        if (adminRole is null)
        {
            return 0;
        }

        var adminUserIds = await dbContext.Set<IdentityUserRole<string>>()
            .Where(x => x.RoleId == adminRole.Id)
            .Select(x => x.UserId)
            .ToListAsync(cancellationToken);
        if (adminUserIds.Count == 0)
        {
            return 0;
        }

        return await userManager.Users.CountAsync(
            x => x.TenantId == tenantId && adminUserIds.Contains(x.Id) && !x.IsDeleted,
            cancellationToken);
    }
}

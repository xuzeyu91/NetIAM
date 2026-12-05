using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Identity;
using NetIAM.Infrastructure.Persistence;
using NetIAM.Infrastructure.Services;

namespace NetIAM.OpenApi;

/// <summary>
/// eIAM-compatible private OpenAPI endpoints. All management endpoints are tenant-scoped by the
/// access token and require the matching scope; the X-Tenant-Id header is deliberately ignored.
/// </summary>
public static class OpenApiEndpoints
{
    public sealed record GetAccessTokenRequest(string? ClientId, string? ClientSecret);

    public static RouteGroupBuilder MapOpenApiEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").WithTags("eIAM Compatible OpenAPI");
        MapAuth(api);
        MapUsers(api);
        MapOrganizations(api);
        return api;
    }

    private static void MapAuth(RouteGroupBuilder api)
    {
        api.MapPost("/auth/access_token", async (
            HttpContext context,
            IOpenApiTokenService tokenService,
            GetAccessTokenRequest? request,
            CancellationToken cancellationToken) =>
        {
            request ??= new GetAccessTokenRequest(null, null);
            var requestId = context.TraceIdentifier;

            if (string.IsNullOrWhiteSpace(request.ClientId) || string.IsNullOrWhiteSpace(request.ClientSecret))
            {
                return Results.Json(OpenApiResponse<TokenResult>.Fail(OpenApiStatus.InvalidClient, requestId));
            }

            var (code, token) = await tokenService.IssueAsync(
                request.ClientId,
                request.ClientSecret,
                cancellationToken);

            return code == OpenApiStatus.Success && token is not null
                ? Results.Json(OpenApiResponse<TokenResult>.Success(
                    new TokenResult(token, 7200), requestId))
                : Results.Json(OpenApiResponse<TokenResult>.Fail(code, requestId));
        })
        .AllowAnonymous()
        .WithSummary("Get access_token (client credentials)");
    }

    private sealed record TokenResult(string AccessToken, int ExpiresIn);

    private static void MapUsers(RouteGroupBuilder api)
    {
        var users = api.MapGroup("/account/user");

        users.MapGet("/list", async (
            HttpContext context,
            NetIamDbContext db,
            string? username,
            string? email,
            string? externalId,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default) =>
        {
            var tenantId = TenantIdOf(context.User);
            var query = db.Users
                .AsNoTracking()
                .Where(x => x.TenantId == tenantId && !x.IsDeleted);

            if (!string.IsNullOrWhiteSpace(username))
            {
                query = query.Where(x => x.UserName != null && x.UserName.Contains(username));
            }

            if (!string.IsNullOrWhiteSpace(email))
            {
                query = query.Where(x => x.Email != null && x.Email.Contains(email));
            }

            if (!string.IsNullOrWhiteSpace(externalId))
            {
                query = query.Where(x => x.ExternalId == externalId);
            }

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);
            var total = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderBy(x => x.UserName)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => ToResult(x))
                .ToListAsync(cancellationToken);

            return Results.Json(OpenApiResponse<OpenApiPageResult<OpenApiUserResult>>.Success(
                new OpenApiPageResult<OpenApiUserResult>(page, pageSize, total, items),
                context.TraceIdentifier));
        }).RequireAuthorization(OpenApiScopes.UserRead);

        users.MapGet("/user_id", async (
            HttpContext context,
            NetIamDbContext db,
            string? externalId,
            string? phoneNumber,
            string? email,
            string? username,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            var provided = new[] { externalId, phoneNumber, email, username }
                .Count(x => !string.IsNullOrWhiteSpace(x));
            if (provided != 1)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.InvalidParameter, requestId,
                    "exactly one lookup parameter is required"));
            }

            var tenantId = TenantIdOf(context.User);
            var query = db.Users
                .AsNoTracking()
                .Where(x => x.TenantId == tenantId && !x.IsDeleted);

            if (!string.IsNullOrWhiteSpace(externalId))
            {
                query = query.Where(x => x.ExternalId == externalId);
            }
            else if (!string.IsNullOrWhiteSpace(phoneNumber))
            {
                query = query.Where(x => x.PhoneNumber == phoneNumber);
            }
            else if (!string.IsNullOrWhiteSpace(email))
            {
                query = query.Where(x => x.Email == email);
            }
            else
            {
                query = query.Where(x => x.UserName == username);
            }

            var user = await query.FirstOrDefaultAsync(cancellationToken);
            return user is null
                ? Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.UserNotExist, requestId))
                : Results.Json(OpenApiResponse<string>.Success(user.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.UserRead);

        users.MapGet("/{id}", async (
            HttpContext context,
            NetIamDbContext db,
            string id,
            CancellationToken cancellationToken) =>
        {
            var user = await FindUserAsync(db, TenantIdOf(context.User), id, cancellationToken);
            return user is null
                ? Results.Json(OpenApiResponse<OpenApiUserResult>.Fail(OpenApiStatus.UserNotExist, context.TraceIdentifier))
                : Results.Json(OpenApiResponse<OpenApiUserResult>.Success(ToResult(user), context.TraceIdentifier));
        }).RequireAuthorization(OpenApiScopes.UserRead);

        users.MapPost("/create", async (
            HttpContext context,
            UserManager<NetIamIdentityUser> userManager,
            IAuditService auditService,
            OpenApiCreateUserRequest request,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.InvalidParameter, requestId));
            }

            var tenantId = TenantIdOf(context.User);
            var user = new NetIamIdentityUser
            {
                TenantId = tenantId,
                UserName = request.Username,
                DisplayName = request.DisplayName,
                Email = request.Email,
                PhoneNumber = request.PhoneNumber,
                ExternalId = request.ExternalId,
                CreateBy = ClientIdOf(context.User)
            };

            var result = await userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                return Results.Json(OpenApiResponse<string>.Fail(
                    OpenApiStatus.InvalidParameter,
                    requestId,
                    string.Join("; ", result.Errors.Select(x => x.Description))));
            }

            await auditService.WriteAsync(
                new AuditWriteRequest(
                    tenantId,
                    "openapi.user.created",
                    $"User {request.Username} created via OpenAPI.",
                    ActorType: "client",
                    ActorId: ClientIdOf(context.User),
                    TargetJson: $$"""{"userId":"{{user.Id}}"}""",
                    RequestId: requestId),
                cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(user.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.UserWrite);

        users.MapPut("/update", async (
            HttpContext context,
            UserManager<NetIamIdentityUser> userManager,
            IAuditService auditService,
            OpenApiUpdateUserRequest request,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            var tenantId = TenantIdOf(context.User);
            var user = await FindUserAsync(userManager, tenantId, request.Id, cancellationToken);
            if (user is null)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.UserNotExist, requestId));
            }

            user.DisplayName = request.DisplayName;
            user.Email = request.Email;
            user.PhoneNumber = request.PhoneNumber;
            user.ExternalId = request.ExternalId;
            user.UpdateTime = DateTimeOffset.UtcNow;

            var result = await userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                return Results.Json(OpenApiResponse<string>.Fail(
                    OpenApiStatus.InvalidParameter,
                    requestId,
                    string.Join("; ", result.Errors.Select(x => x.Description))));
            }

            await auditService.WriteAsync(
                new AuditWriteRequest(
                    tenantId,
                    "openapi.user.updated",
                    $"User {user.UserName} updated via OpenAPI.",
                    TargetJson: $$"""{"userId":"{{user.Id}}"}""",
                    RequestId: requestId),
                cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(user.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.UserWrite);

        users.MapDelete("/delete/{id}", async (
            HttpContext context,
            UserManager<NetIamIdentityUser> userManager,
            IAuditService auditService,
            string id,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            var tenantId = TenantIdOf(context.User);
            var user = await FindUserAsync(userManager, tenantId, id, cancellationToken);
            if (user is null)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.UserNotExist, requestId));
            }

            user.IsDeleted = true;
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.MaxValue;
            user.UpdateTime = DateTimeOffset.UtcNow;
            await userManager.UpdateAsync(user);

            await auditService.WriteAsync(
                new AuditWriteRequest(
                    tenantId,
                    "openapi.user.deleted",
                    $"User {user.UserName} deleted via OpenAPI.",
                    TargetJson: $$"""{"userId":"{{user.Id}}"}""",
                    RequestId: requestId),
                cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(user.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.UserWrite);

        users.MapPut("/enable/{id}", async (
            HttpContext context,
            UserManager<NetIamIdentityUser> userManager,
            string id,
            CancellationToken cancellationToken) =>
            await ChangeStatusAsync(context, userManager, id, null, cancellationToken))
            .RequireAuthorization(OpenApiScopes.UserWrite);

        users.MapPut("/disable/{id}", async (
            HttpContext context,
            UserManager<NetIamIdentityUser> userManager,
            string id,
            CancellationToken cancellationToken) =>
            await ChangeStatusAsync(context, userManager, id, DateTimeOffset.MaxValue, cancellationToken))
            .RequireAuthorization(OpenApiScopes.UserWrite);
    }

    private static void MapOrganizations(RouteGroupBuilder api)
    {
        var organizations = api.MapGroup("/account/organization");

        organizations.MapGet("/{id}", async (
            HttpContext context,
            NetIamDbContext db,
            string id,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(
                x => x.Id == id && x.TenantId == TenantIdOf(context.User) && !x.IsDeleted,
                cancellationToken);
            return entity is null
                ? Results.Json(OpenApiResponse<OpenApiOrganizationResult>.Fail(
                    OpenApiStatus.DepartmentNotExist, context.TraceIdentifier))
                : Results.Json(OpenApiResponse<OpenApiOrganizationResult>.Success(ToResult(entity), context.TraceIdentifier));
        }).RequireAuthorization(OpenApiScopes.OrganizationRead);

        organizations.MapGet("/{externalId}/id", async (
            HttpContext context,
            NetIamDbContext db,
            string externalId,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(
                x => x.ExternalId == externalId && x.TenantId == TenantIdOf(context.User) && !x.IsDeleted,
                cancellationToken);
            return entity is null
                ? Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.DepartmentNotExist, context.TraceIdentifier))
                : Results.Json(OpenApiResponse<string>.Success(entity.Id, context.TraceIdentifier));
        }).RequireAuthorization(OpenApiScopes.OrganizationRead);

        organizations.MapGet("/{parentId}/lst", async (
            HttpContext context,
            NetIamDbContext db,
            string parentId,
            CancellationToken cancellationToken) =>
        {
            var tenantId = TenantIdOf(context.User);
            var items = await db.Organizations
                .AsNoTracking()
                .Where(x => x.TenantId == tenantId && !x.IsDeleted && x.ParentId == parentId)
                .OrderBy(x => x.Name)
                .Select(x => ToResult(x))
                .ToListAsync(cancellationToken);
            return Results.Json(OpenApiResponse<IReadOnlyList<OpenApiOrganizationResult>>.Success(
                items, context.TraceIdentifier));
        }).RequireAuthorization(OpenApiScopes.OrganizationRead);

        organizations.MapPost("/create", async (
            HttpContext context,
            NetIamDbContext db,
            OpenApiCreateOrganizationRequest request,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Code))
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.InvalidParameter, requestId));
            }

            var tenantId = TenantIdOf(context.User);
            var parent = string.IsNullOrWhiteSpace(request.ParentId)
                ? null
                : await db.Organizations.FirstOrDefaultAsync(
                    x => x.Id == request.ParentId && x.TenantId == tenantId && !x.IsDeleted,
                    cancellationToken);
            if (!string.IsNullOrWhiteSpace(request.ParentId) && parent is null)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.DepartmentNotExist, requestId));
            }

            var entity = new OrganizationEntity
            {
                TenantId = tenantId,
                Name = request.Name,
                Code = request.Code,
                ExternalId = request.ExternalId,
                ParentId = parent?.Id,
                Path = parent is null ? "/" : $"{parent.Path}{parent.Id}/",
                DisplayPath = parent is null ? $"/{request.Name}" : $"{parent.DisplayPath}/{request.Name}",
                DataOrigin = DataOriginType.Local,
                CreateBy = ClientIdOf(context.User)
            };
            db.Organizations.Add(entity);
            await db.SaveChangesAsync(cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(entity.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.OrganizationWrite);

        organizations.MapPut("/update", async (
            HttpContext context,
            NetIamDbContext db,
            OpenApiUpdateOrganizationRequest request,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            var entity = await db.Organizations.FirstOrDefaultAsync(
                x => x.Id == request.Id && x.TenantId == TenantIdOf(context.User) && !x.IsDeleted,
                cancellationToken);
            if (entity is null)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.DepartmentNotExist, requestId));
            }

            entity.Name = request.Name;
            entity.ExternalId = request.ExternalId;
            entity.UpdateTime = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(entity.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.OrganizationWrite);

        organizations.MapDelete("/delete/{id}", async (
            HttpContext context,
            NetIamDbContext db,
            string id,
            CancellationToken cancellationToken) =>
        {
            var requestId = context.TraceIdentifier;
            var tenantId = TenantIdOf(context.User);
            var entity = await db.Organizations.FirstOrDefaultAsync(
                x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted,
                cancellationToken);
            if (entity is null)
            {
                return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.DepartmentNotExist, requestId));
            }

            if (await db.Organizations.AnyAsync(
                    x => x.TenantId == tenantId && x.ParentId == id && !x.IsDeleted, cancellationToken))
            {
                return Results.Json(OpenApiResponse<string>.Fail(
                    OpenApiStatus.InternalServerError, requestId, "department has sub department, can't delete"));
            }

            if (await db.Set<OrganizationMemberEntity>().AnyAsync(
                    x => x.TenantId == tenantId && x.OrganizationId == id && !x.IsDeleted, cancellationToken))
            {
                return Results.Json(OpenApiResponse<string>.Fail(
                    OpenApiStatus.InternalServerError, requestId, "department has active members, can't delete"));
            }

            entity.IsDeleted = true;
            entity.UpdateTime = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            return Results.Json(OpenApiResponse<string>.Success(entity.Id, requestId));
        }).RequireAuthorization(OpenApiScopes.OrganizationWrite);
    }

    private static async Task<IResult> ChangeStatusAsync(
        HttpContext context,
        UserManager<NetIamIdentityUser> userManager,
        string id,
        DateTimeOffset? lockoutEnd,
        CancellationToken cancellationToken)
    {
        var requestId = context.TraceIdentifier;
        var user = await FindUserAsync(userManager, TenantIdOf(context.User), id, cancellationToken);
        if (user is null)
        {
            return Results.Json(OpenApiResponse<string>.Fail(OpenApiStatus.UserNotExist, requestId));
        }

        user.LockoutEnd = lockoutEnd;
        user.UpdateTime = DateTimeOffset.UtcNow;
        await userManager.UpdateAsync(user);
        return Results.Json(OpenApiResponse<string>.Success(user.Id, requestId));
    }

    private static Task<NetIamIdentityUser?> FindUserAsync(
        NetIamDbContext db,
        string tenantId,
        string id,
        CancellationToken cancellationToken)
        => db.Users.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);

    private static Task<NetIamIdentityUser?> FindUserAsync(
        UserManager<NetIamIdentityUser> userManager,
        string tenantId,
        string id,
        CancellationToken cancellationToken)
        => userManager.Users.FirstOrDefaultAsync(
            x => x.Id == id && x.TenantId == tenantId && !x.IsDeleted, cancellationToken);

    private static OpenApiUserResult ToResult(NetIamIdentityUser user)
        => new(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.Email,
            user.PhoneNumber,
            user.ExternalId,
            user.LockoutEnd,
            user.CreateTime);

    private static OpenApiOrganizationResult ToResult(OrganizationEntity organization)
        => new(
            organization.Id,
            organization.Name,
            organization.Code,
            organization.ExternalId,
            organization.ParentId,
            organization.Path);

    private static string TenantIdOf(ClaimsPrincipal user)
        => user.FindFirstValue("tenant_id") ?? string.Empty;

    private static string? ClientIdOf(ClaimsPrincipal user)
        => user.FindFirstValue("client_id");
}

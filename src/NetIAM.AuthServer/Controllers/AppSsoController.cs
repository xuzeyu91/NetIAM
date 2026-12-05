using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using NetIAM.Infrastructure.Services;

namespace NetIAM.AuthServer.Controllers;

/// <summary>Application JWT SSO, form-fill SSO and OIDC detail endpoints.</summary>
[ApiController]
[Route("api/sso")]
public sealed class AppSsoController(
    IAppSsoService appSsoService,
    ITenantContextAccessor tenantContextAccessor,
    IAuditService auditService) : ControllerBase
{
    [HttpGet("{appCode}/jwt")]
    public async Task<IActionResult> Jwt(
        string appCode,
        [FromQuery] string? userId,
        [FromQuery] string? redirectUri,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var resolvedUserId = ResolveUserId(userId);
        if (string.IsNullOrWhiteSpace(resolvedUserId))
        {
            return BadRequest("Missing userId.");
        }

        var result = await appSsoService.BuildJwtAsync(tenantId, appCode, resolvedUserId, cancellationToken);
        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.app.jwt.issued",
                $"JWT SSO assertion issued for app {appCode}.",
                ActorType: "user",
                ActorId: resolvedUserId,
                RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

        return Ok(new
        {
            result.AppCode,
            result.Algorithm,
            result.Subject,
            result.Token,
            loginUrl = string.IsNullOrWhiteSpace(redirectUri)
                ? null
                : $"{redirectUri}{(redirectUri.Contains('?') ? '&' : '?')}jwt={Uri.EscapeDataString(result.Token)}"
        });
    }

    [HttpGet("{appCode}/form-fill")]
    public async Task<IActionResult> FormFill(
        string appCode,
        [FromQuery] string? userId,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var resolvedUserId = ResolveUserId(userId);
        if (string.IsNullOrWhiteSpace(resolvedUserId))
        {
            return BadRequest("Missing userId.");
        }

        var html = await appSsoService.BuildFormFillHtmlAsync(tenantId, appCode, resolvedUserId, cancellationToken);
        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.app.form-fill.issued",
                $"Form-fill SSO page issued for app {appCode}.",
                ActorType: "user",
                ActorId: resolvedUserId,
                RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

        return Content(html, "text/html", Encoding.UTF8);
    }

    [HttpGet("{appCode}/oidc-details")]
    public async Task<IActionResult> OidcDetails(string appCode, CancellationToken cancellationToken)
    {
        var details = await appSsoService.GetOidcDetailsAsync(
            tenantContextAccessor.GetTenantId(), appCode, cancellationToken);
        return details is null ? NotFound() : Ok(details);
    }

    private string? ResolveUserId(string? userId)
        => userId
           ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? User.FindFirstValue("sub")
           ?? Request.Headers["X-Acting-User-Id"].ToString();
}

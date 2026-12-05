using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetIAM.Domain.Entities;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Identity;
using NetIAM.Infrastructure.Persistence;
using NetIAM.Infrastructure.Services;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace NetIAM.AuthServer.Controllers;

/// <summary>
/// OIDC authorization and end-session passthrough endpoints. Token, introspection and userinfo
/// endpoints are handled by OpenIddict itself.
/// </summary>
[ApiController]
public sealed class OidcController(
    IOpenIddictApplicationManager applicationManager,
    NetIamDbContext dbContext,
    IDataProtectionProvider dataProtectionProvider,
    ITenantContextAccessor tenantContextAccessor,
    ISessionTerminationService sessionTerminationService,
    ISessionRevocationService sessionRevocationService,
    IAuditService auditService) : ControllerBase
{
    private readonly IDataProtector _ticketProtector =
        dataProtectionProvider.CreateProtector("NetIAM.Auth.LocalLoginTicket.v1");

    [HttpGet("connect/authorize")]
[HttpDelete("/api/v1/authn/delete/{id}")]
[HttpGet("/api/v1/auth")]
[HttpGet("/api/v1/authn")]
[HttpGet("/api/v1/authn/get/{id}")]
[HttpGet("/api/v1/authn/list")]
[HttpGet("/authn/quantity")]
[HttpGet("/authn/zone")]
[HttpPost("/api/v1/authn/create")]
[HttpPut("/api/v1/authn/disable/{id}")]
[HttpPut("/api/v1/authn/enable/{id}")]
[HttpPut("/api/v1/authn/update")]
    public async Task<IActionResult> Authorize(CancellationToken cancellationToken)
    {
        var clientId = Request.Query["client_id"].ToString();
        var redirectUri = Request.Query["redirect_uri"].ToString();
        var scopes = Request.Query["scope"].ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri))
        {
            return BadRequest("client_id and redirect_uri are required.");
        }

        var application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
        if (application is null)
        {
            return Forbid(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictConstants.Parameters.Error] = OpenIddictConstants.Errors.InvalidClient,
                    [OpenIddictConstants.Parameters.ErrorDescription] = "Unknown client."
                }));
        }

        var redirectUris = await applicationManager.GetRedirectUrisAsync(application, cancellationToken);
        if (!redirectUris.Contains(redirectUri, StringComparer.Ordinal))
        {
            return BadRequest("Invalid redirect_uri.");
        }

        var ticket = Request.Query["login_ticket"].FirstOrDefault()
            ?? Request.Headers["X-Login-Ticket"].ToString();
        if (!TryResolveTicket(ticket, out var tenantId, out var userId, out var sessionId, out var ticketError))
        {
            return BadRequest(ticketError);
        }

        var user = await dbContext.Users.FindAsync([userId], cancellationToken);
        if (user is null || user.TenantId != tenantId || user.IsDeleted)
        {
            return Unauthorized();
        }

        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Subject, user.Id));
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Name, user.UserName ?? string.Empty));
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            identity.AddClaim(new Claim(OpenIddictConstants.Claims.Email, user.Email));
        }

        identity.AddClaim(new Claim("sid", sessionId));

        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes.Intersect(new[]
        {
            OpenIddictConstants.Scopes.OpenId,
            OpenIddictConstants.Scopes.Profile,
            OpenIddictConstants.Scopes.Email,
            "netiam.api"
        }));
        principal.SetResources(clientId);
        foreach (var claim in principal.Claims)
        {
            claim.SetDestinations(
                OpenIddictConstants.Destinations.AccessToken,
                OpenIddictConstants.Destinations.IdentityToken);
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.oidc.authorize",
                $"OIDC authorization issued for client {clientId}.",
                ActorType: "user",
                ActorId: user.Id,
                SessionId: sessionId,
                RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

        await HttpContext.SignInAsync(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = false });
        return new EmptyResult();
    }

    [HttpGet("connect/endsession")]
    public async Task<IActionResult> EndSession(CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var clientId = Request.Query["client_id"].ToString();
        var sessionId = Request.Query["sid"].ToString();
        var redirectUri = Request.Query["post_logout_redirect_uri"].ToString();

        object? application = null;
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
            if (application is null)
            {
                return BadRequest("Unknown client.");
            }

            if (!string.IsNullOrWhiteSpace(redirectUri)
                && !await applicationManager.ValidatePostLogoutRedirectUriAsync(
                    application, redirectUri, cancellationToken))
            {
                return BadRequest("Invalid post_logout_redirect_uri.");
            }
        }

        var frontChannelUris = new List<string>();
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            var oidcConfigs = await dbContext.AppSsoConfigs
                .Where(x => x.TenantId == tenantId
                            && x.SsoMode == AppSsoMode.Oidc
                            && x.Enabled
                            && !x.IsDeleted)
                .ToListAsync(cancellationToken);
            foreach (var config in oidcConfigs)
            {
                using var json = JsonDocument.Parse(config.ConfigJson);
                var root = json.RootElement;
                if (!root.TryGetProperty("clientId", out var configuredClient)
                    || !string.Equals(configuredClient.GetString(), clientId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (root.TryGetProperty("frontChannelLogoutUris", out var uris)
                    && uris.ValueKind == JsonValueKind.Array)
                {
                    frontChannelUris.AddRange(
                        uris.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x))!);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            await sessionRevocationService.RevokeAsync(tenantId, sessionId, cancellationToken);
            await sessionTerminationService.TerminateBySessionIdAsync(tenantId, sessionId, cancellationToken);
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.oidc.end-session",
                $"OIDC end-session processed for client {clientId ?? "<none>"}.",
                ActorType: "user",
                SessionId: sessionId,
                RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

        await HttpContext.SignOutAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

        var iframes = new StringBuilder();
        foreach (var frontChannelUri in frontChannelUris.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var logoutUrl = frontChannelUri.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            var encoded = System.Net.WebUtility.HtmlEncode(
                $"{frontChannelUri}{logoutUrl}sid={Uri.EscapeDataString(sessionId)}&iss={Uri.EscapeDataString($"{Request.Scheme}://{Request.Host}")}");
            iframes.Append($"<iframe src=\"{encoded}\" style=\"display:none\"></iframe>");
        }

        var redirectScript = string.IsNullOrWhiteSpace(redirectUri)
            ? string.Empty
            : $"setTimeout(function(){{window.location.href={JsonSerializer.Serialize(redirectUri)};}},300);";

        var html = $"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><title>Signed out</title></head>
            <body>
              <p>You have been signed out.</p>
              {iframes}
              <script>{redirectScript}</script>
            </body>
            </html>
            """;
        return Content(html, "text/html", Encoding.UTF8);
    }

    private bool TryResolveTicket(
        string? ticket,
        out string tenantId,
        out string userId,
        out string sessionId,
        out string? error)
    {
        tenantId = string.Empty;
        userId = string.Empty;
        sessionId = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(ticket))
        {
            error = "Missing login_ticket. Sign in with /api/auth/local-login first.";
            return false;
        }

        try
        {
            var parts = _ticketProtector.Unprotect(ticket).Split('|');
            if (parts.Length < 4
                || !DateTimeOffset.TryParse(parts[2], out var expiresAt)
                || expiresAt <= DateTimeOffset.UtcNow)
            {
                error = "Invalid or expired login ticket.";
                return false;
            }

            tenantId = parts[0];
            userId = parts[1];
            sessionId = parts[3];
            return true;
        }
        catch (Exception)
        {
            error = "Invalid login ticket.";
            return false;
        }
    }
}

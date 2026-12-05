using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using NetIAM.Domain.Contracts;
using NetIAM.Infrastructure.Services;

namespace NetIAM.AuthServer.Controllers;

[ApiController]
[Route("saml2")]
public sealed class SamlController(
    ISamlService samlService,
    ITenantContextAccessor tenantContextAccessor,
    IAuditService auditService) : ControllerBase
{
    [HttpGet("metadata/{tenantId?}")]
    public async Task<IActionResult> Metadata(string? tenantId, CancellationToken cancellationToken)
    {
        var resolvedTenantId = string.IsNullOrWhiteSpace(tenantId)
            ? tenantContextAccessor.GetTenantId()
            : tenantId;
        var baseUri = $"{Request.Scheme}://{Request.Host}";

        var xml = await samlService.BuildMetadataXmlAsync(resolvedTenantId, baseUri, cancellationToken);
        return Content(xml, "application/samlmetadata+xml", Encoding.UTF8);
    }

    [HttpGet("sso/{serviceProviderCode}")]
    public async Task<IActionResult> Sso(
        string serviceProviderCode,
        [FromQuery] string? userId,
        [FromQuery] string? relayState,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var resolvedUserId =
            userId
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? Request.Headers["X-Acting-User-Id"].ToString();
        if (string.IsNullOrWhiteSpace(resolvedUserId))
        {
            return BadRequest("Missing userId. Supply query userId or authenticated subject.");
        }

        var html = await samlService.BuildHttpPostHtmlAsync(
            new SamlSsoRequest(tenantId, serviceProviderCode, resolvedUserId, relayState),
            cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.saml.sso.issued",
                $"SAML SSO response issued for SP {serviceProviderCode}.",
                ActorType: "user",
                ActorId: resolvedUserId),
            cancellationToken);

        return Content(html, "text/html", Encoding.UTF8);
    }

    [HttpGet("slo/{serviceProviderCode}")]
    public async Task<IActionResult> SingleLogout(
        string serviceProviderCode,
        [FromQuery] string? userId,
        [FromQuery] string? sessionIndex,
        [FromQuery] string? relayState,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var resolvedUserId =
            userId
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub")
            ?? Request.Headers["X-Acting-User-Id"].ToString();
        if (string.IsNullOrWhiteSpace(resolvedUserId))
        {
            return BadRequest("Missing userId. Supply query userId or authenticated subject.");
        }

        var html = await samlService.BuildLogoutRequestHtmlAsync(
            tenantId,
            serviceProviderCode,
            resolvedUserId,
            sessionIndex,
            relayState,
            cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.saml.slo.requested",
                $"SAML LogoutRequest issued for SP {serviceProviderCode}.",
                ActorType: "user",
                ActorId: resolvedUserId),
            cancellationToken);

        return Content(html, "text/html", Encoding.UTF8);
    }

    [HttpPost("sls/{serviceProviderCode}")]
    public async Task<IActionResult> SingleLogoutServicePost(
        string serviceProviderCode,
        [FromForm] string? SAMLRequest,
        [FromForm] string? SAMLResponse,
        [FromForm] string? RelayState,
        CancellationToken cancellationToken)
    {
        var message = SAMLRequest ?? SAMLResponse;
        return await HandleSingleLogoutServiceAsync(
            serviceProviderCode,
            message,
            RelayState,
            cancellationToken);
    }

    [HttpGet("sls/{serviceProviderCode}")]
    public async Task<IActionResult> SingleLogoutServiceGet(
        string serviceProviderCode,
        [FromQuery(Name = "SAMLRequest")] string? samlRequest,
        [FromQuery(Name = "SAMLResponse")] string? samlResponse,
        [FromQuery(Name = "RelayState")] string? relayState,
        CancellationToken cancellationToken)
    {
        var message = samlRequest ?? samlResponse;
        return await HandleSingleLogoutServiceAsync(
            serviceProviderCode,
            message,
            relayState,
            cancellationToken);
    }

    private async Task<IActionResult> HandleSingleLogoutServiceAsync(
        string serviceProviderCode,
        string? message,
        string? relayState,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (string.IsNullOrWhiteSpace(message))
        {
            return BadRequest("SAMLRequest or SAMLResponse is required.");
        }

        string? inResponseTo = null;
        try
        {
            var xml = Encoding.UTF8.GetString(Convert.FromBase64String(message));
            var match = System.Text.RegularExpressions.Regex.Match(
                xml, "InResponseTo=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success)
            {
                inResponseTo = match.Groups[1].Value;
            }
        }
        catch (FormatException)
        {
            return BadRequest("Invalid Base64 SAML message.");
        }

        var html = await samlService.BuildLogoutResponseHtmlAsync(
            tenantId,
            serviceProviderCode,
            inResponseTo,
            relayState,
            cancellationToken);

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.saml.sls.received",
                $"SAML Single Logout Service handled for SP {serviceProviderCode}.",
                TargetJson: $$"""{"inResponseTo":"{{inResponseTo ?? string.Empty}}"}""",
                RequestId: HttpContext.TraceIdentifier),
            cancellationToken);

        return Content(html, "text/html", Encoding.UTF8);
    }

    [HttpPost("acs/{serviceProviderCode}")]
    public async Task<IActionResult> Acs(
        string serviceProviderCode,
        [FromForm] string? SAMLResponse,
        [FromForm] string? RelayState,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        if (string.IsNullOrWhiteSpace(SAMLResponse))
        {
            return BadRequest("SAMLResponse is required.");
        }

        string preview;
        try
        {
            var bytes = Convert.FromBase64String(SAMLResponse);
            preview = Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            preview = "Invalid Base64 SAMLResponse.";
        }

        await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantId,
                "auth.saml.acs.received",
                $"SAML ACS response received for SP {serviceProviderCode}.",
                TargetJson: $$"""{"relayState":"{{RelayState ?? string.Empty}}"}"""),
            cancellationToken);

        return Ok(new
        {
            accepted = true,
            serviceProviderCode,
            relayState = RelayState,
            preview = preview.Length > 500 ? $"{preview[..500]}..." : preview
        });
    }
}

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Identity;
using NetIAM.Infrastructure.Persistence;
using NetIAM.Infrastructure.Services;
using NetIAM.PortalApi.Services;

namespace NetIAM.PortalApi.Controllers;

/// <summary>Portal login, logout, OTP and password recovery flows.</summary>
[ApiController]
[Route("api/portal/auth")]
public sealed class PortalAuthController(
    UserManager<NetIamIdentityUser> userManager,
    NetIamDbContext dbContext,
    IDistributedCache cache,
    IPortalSignInService signInService,
    ITenantContextAccessor tenantContextAccessor,
    IAuditService auditService,
    IConfiguration configuration,
    IExternalAuthConnectorFactory connectorFactory,
    PortalAuthCodeDelivery codeDelivery) : ControllerBase
{
    public sealed record LoginRequest(string Username, string Password);
    public sealed record OtpRequest(string Username);
    public sealed record OtpVerifyRequest(string Username, string Code);
    public sealed record ForgotPasswordRequest(string Username);
    public sealed record ResetPasswordRequest(string Username, string Token, string NewPassword);
    public sealed record SendCodeRequest(string ProviderCode, string Channel, string Destination);

    private const string OtpKeyPrefix = "netiam:portal:otp:";
    private const string ResetKeyPrefix = "netiam:portal:reset:";

    [HttpPost("code/send")]
    public async Task<IActionResult> SendCode([FromBody] SendCodeRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var channel = request.Channel.Equals("mail", StringComparison.OrdinalIgnoreCase)
            ? AuthCodeChannel.Mail
            : request.Channel.Equals("sms", StringComparison.OrdinalIgnoreCase)
                ? AuthCodeChannel.Sms
                : AuthCodeChannel.Mail;

        var expectedType = channel == AuthCodeChannel.Mail
            ? ExternalProviderType.Mail
            : ExternalProviderType.Sms;
        var provider = await dbContext.IdentityProviders.FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.Code == request.ProviderCode
                 && x.ProviderType == expectedType && x.Enabled && !x.IsDeleted,
            cancellationToken);
        if (provider is null)
        {
            return NotFound("Mail/SMS identity provider not found.");
        }

        if (connectorFactory.Resolve((ConnectorProviderType)(int)expectedType) is not ICodeAuthConnector connector)
        {
            return BadRequest("Provider does not support one-time codes.");
        }

        await connector.SendCodeAsync(
            new IdentityProviderSettings(provider.Code, provider.ConfigJson),
            request.Destination,
            cancellationToken);

        await AuditAsync(
            "portal.auth.code.sent",
            $"One-time code issued via {channel} for {request.Destination}.",
            "success",
            null,
            cancellationToken);

        return Ok(new
        {
            sent = true,
            code = ExposeSecrets()
                ? await codeDelivery.PeekAsync(channel, request.Destination, cancellationToken)
                : null
        });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await FindUserAsync(tenantId, request.Username, cancellationToken);
        if (user is null || !await userManager.CheckPasswordAsync(user, request.Password))
        {
            if (user is not null)
            {
                await userManager.AccessFailedAsync(user);
            }

            await AuditAsync("portal.auth.login.failed", $"Login failed for {request.Username}.", "failed", null, cancellationToken);
            return Unauthorized("Invalid username or password.");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        var sessionId = Guid.NewGuid().ToString("N");
        await signInService.SignInAsync(HttpContext, tenantId, user, sessionId);
        await AuditAsync("portal.auth.login.succeeded", $"User {user.UserName} signed in.", "success", sessionId, cancellationToken);

        return Ok(BuildSessionResponse(tenantId, user, sessionId));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var sessionId = User.FindFirstValue("sid") ?? string.Empty;
        await signInService.SignOutAsync(HttpContext);
        await AuditAsync("portal.auth.logout", "User signed out.", "success", sessionId, cancellationToken);
        return Ok(new { signedOut = true });
    }

    [HttpPost("otp/send")]
    public async Task<IActionResult> SendOtp([FromBody] OtpRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await FindUserAsync(tenantId, request.Username, cancellationToken);
        if (user is null)
        {
            return Ok(new { sent = true });
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        await cache.SetStringAsync(
            OtpKeyPrefix + tenantId + ":" + user.Id,
            Hash(code),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5) },
            cancellationToken);

        await AuditAsync("portal.auth.otp.sent", $"OTP issued for {user.UserName}.", "success", null, cancellationToken);
        return Ok(new
        {
            sent = true,
            code = ExposeSecrets() ? code : null
        });
    }

    [HttpPost("otp/verify")]
    public async Task<IActionResult> VerifyOtp([FromBody] OtpVerifyRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await FindUserAsync(tenantId, request.Username, cancellationToken);
        if (user is null)
        {
            return Unauthorized("Invalid OTP.");
        }

        var key = OtpKeyPrefix + tenantId + ":" + user.Id;
        var expectedHash = await cache.GetStringAsync(key, cancellationToken);
        if (string.IsNullOrWhiteSpace(expectedHash)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Hash(request.Code)),
                Encoding.UTF8.GetBytes(expectedHash)))
        {
            return Unauthorized("Invalid OTP.");
        }

        await cache.RemoveAsync(key, cancellationToken);
        var sessionId = Guid.NewGuid().ToString("N");
        await signInService.SignInAsync(HttpContext, tenantId, user, sessionId);
        await AuditAsync("portal.auth.otp.verified", $"User {user.UserName} signed in with OTP.", "success", sessionId, cancellationToken);
        return Ok(BuildSessionResponse(tenantId, user, sessionId));
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await FindUserAsync(tenantId, request.Username, cancellationToken);
        if (user is null)
        {
            return Ok(new { sent = true });
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        await cache.SetStringAsync(
            ResetKeyPrefix + tenantId + ":" + user.Id,
            Hash(token),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30) },
            cancellationToken);

        await AuditAsync("portal.auth.password.reset.requested", $"Password reset requested for {user.UserName}.", "success", null, cancellationToken);
        return Ok(new
        {
            sent = true,
            token = ExposeSecrets() ? token : null
        });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContextAccessor.GetTenantId();
        var user = await FindUserAsync(tenantId, request.Username, cancellationToken);
        if (user is null)
        {
            return BadRequest("Invalid reset request.");
        }

        var key = ResetKeyPrefix + tenantId + ":" + user.Id;
        var expectedHash = await cache.GetStringAsync(key, cancellationToken);
        if (string.IsNullOrWhiteSpace(expectedHash)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Hash(request.Token)),
                Encoding.UTF8.GetBytes(expectedHash)))
        {
            return BadRequest("Invalid or expired reset token.");
        }

        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return BadRequest(result.Errors.Select(x => x.Description));
        }

        await cache.RemoveAsync(key, cancellationToken);
        await AuditAsync("portal.auth.password.reset.completed", $"Password reset for {user.UserName}.", "success", null, cancellationToken);
        return Ok(new { changed = true });
    }

    private bool ExposeSecrets()
        => configuration.GetValue("Portal:ExposeOtpAndResetToken", false);

    private async Task<NetIamIdentityUser?> FindUserAsync(string tenantId, string username, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var normalized = username.Trim();
        return await dbContext.Users.FirstOrDefaultAsync(
            x => x.TenantId == tenantId && !x.IsDeleted
                 && (x.UserName == normalized || x.Email == normalized),
            cancellationToken);
    }

    private async Task AuditAsync(
        string eventType,
        string content,
        string resultStatus,
        string? sessionId,
        CancellationToken cancellationToken)
        => await auditService.WriteAsync(
            new AuditWriteRequest(
                tenantContextAccessor.GetTenantId(),
                eventType,
                content,
                resultStatus,
                ActorType: "user",
                RequestId: HttpContext.TraceIdentifier,
                SessionId: sessionId,
                UserAgent: Request.Headers.UserAgent.ToString(),
                IpAddress: HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);

    private static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static object BuildSessionResponse(string tenantId, NetIamIdentityUser user, string sessionId)
        => new
        {
            tenantId,
            userId = user.Id,
            userName = user.UserName,
            displayName = user.DisplayName,
            sessionId,
            expiresAt = DateTimeOffset.UtcNow.AddHours(8)
        };
}

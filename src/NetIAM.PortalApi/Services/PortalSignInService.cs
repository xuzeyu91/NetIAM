using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using NetIAM.Infrastructure.Identity;

namespace NetIAM.PortalApi.Services;

/// <summary>First-class portal login state backed by an authentication cookie.</summary>
public interface IPortalSignInService
{
    Task SignInAsync(HttpContext context, string tenantId, NetIamIdentityUser user, string sessionId);

    Task SignOutAsync(HttpContext context);
}

public sealed class PortalSignInService : IPortalSignInService
{
    public const string Scheme = "PortalCookies";

    public async Task SignInAsync(HttpContext context, string tenantId, NetIamIdentityUser user, string sessionId)
    {
        var identity = new ClaimsIdentity(Scheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id));
        identity.AddClaim(new Claim("sub", user.Id));
        identity.AddClaim(new Claim("tenant_id", tenantId));
        identity.AddClaim(new Claim("sid", sessionId));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.UserName ?? string.Empty));
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            identity.AddClaim(new Claim(ClaimTypes.Email, user.Email));
        }

        await context.SignInAsync(
            Scheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
            });
    }

    public Task SignOutAsync(HttpContext context) => context.SignOutAsync(Scheme);
}

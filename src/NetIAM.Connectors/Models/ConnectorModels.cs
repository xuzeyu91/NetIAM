namespace NetIAM.Connectors.Models;

/// <summary>Parameters required to start an external provider authorization flow.</summary>
public sealed record ExternalAuthRequest(
    string TenantId,
    string ProviderCode,
    string CallbackBaseUri,
    string State,
    string? LoginHint = null);

/// <summary>Callback parameters returned by an external provider.</summary>
public sealed record ExternalAuthCallback(
    string TenantId,
    string ProviderCode,
    string AuthorizationCode,
    string State,
    string? RedirectUri = null,
    string? LoginHint = null);

/// <summary>Normalized external user profile.</summary>
public sealed record ExternalUserProfile(
    string OpenId,
    string? UnionId,
    string? Name,
    string? Email,
    string? Mobile,
    string? AvatarUrl,
    string RawProfileJson);

/// <summary>External provider access token.</summary>
public sealed record ExternalUserAccessToken(
    string AccessToken,
    DateTimeOffset ExpiresAt);

/// <summary>Directory user snapshot produced by a directory sync connector.</summary>
public sealed record DirectoryUserSnapshot(
    string ExternalId,
    string Username,
    string DisplayName,
    string? Email,
    string? Mobile,
    string? DepartmentExternalId);

/// <summary>Directory organization snapshot produced by a directory sync connector.</summary>
public sealed record DirectoryOrganizationSnapshot(
    string ExternalId,
    string Name,
    string? ParentExternalId);

/// <summary>Normalized directory webhook event.</summary>
public sealed record DirectoryNormalizedEvent(
    string EventType,
    string ExternalId,
    string PayloadJson);

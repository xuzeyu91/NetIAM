using NetIAM.Domain.Abstractions;
using NetIAM.Domain.Enums;

namespace NetIAM.Domain.Entities;

/// <summary>Groups used to organize applications in the admin and portal catalogs.</summary>
public sealed class AppGroupEntity : AuditedEntityBase
{
    public string TenantId { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ParentId { get; set; }
    public string? Description { get; set; }
}

/// <summary>Maps a local IAM user to an account in a downstream application.</summary>
public sealed class AppAccountEntity : AuditedEntityBase
{
    public string TenantId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;

    /// <summary>The account identifier used by the downstream application.</summary>
    public string ExternalUserId { get; set; } = string.Empty;

    public string? DisplayName { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>Certificate used for app-level token signing or encryption.</summary>
public sealed class AppCertificateEntity : AuditedEntityBase
{
    public string TenantId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string CertificatePem { get; set; } = string.Empty;
    public string? PrivateKeyPem { get; set; }
    public string? Thumbprint { get; set; }
    public DateTimeOffset NotBefore { get; set; }
    public DateTimeOffset NotAfter { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Application-specific SSO settings for OIDC details, JWT SSO and form-fill SSO.</summary>
public sealed class AppSsoConfigEntity : AuditedEntityBase
{
    public string TenantId { get; set; } = string.Empty;
    public string AppId { get; set; } = string.Empty;
    public AppSsoMode SsoMode { get; set; } = AppSsoMode.Oidc;
    public string ConfigJson { get; set; } = "{}";
    public bool Enabled { get; set; } = true;
}

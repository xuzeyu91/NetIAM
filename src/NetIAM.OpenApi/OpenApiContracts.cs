using System.Security.Cryptography;
using System.Text;

namespace NetIAM.OpenApi;

/// <summary>eIAM-compatible status codes for the private OpenAPI.</summary>
public static class OpenApiStatus
{
    public const string Success = "0";
    public const string InvalidParameter = "10001";
    public const string InternalServerError = "10002";
    public const string InvalidClient = "10003";
    public const string ClientUnauthorized = "10004";
    public const string InvalidAccessToken = "10005";
    public const string UserNotExist = "20001";
    public const string DepartmentNotExist = "20002";

    public static string Message(string code) => code switch
    {
        Success => "success",
        InvalidParameter => "invalid parameter",
        InternalServerError => "internal server error",
        InvalidClient => "invalid client_id or client_secret",
        ClientUnauthorized => "client unauthorized",
        InvalidAccessToken => "invalid access_token",
        UserNotExist => "user is not exist",
        DepartmentNotExist => "department is not exist",
        _ => "unknown error"
    };
}

/// <summary>Response envelope used by eIAM's private OpenAPI.</summary>
public sealed record OpenApiResponse<T>(string Code, string Msg, T? Result, string RequestId)
{
    public static OpenApiResponse<T> Success(T? result = default, string requestId = "")
        => new(OpenApiStatus.Success, OpenApiStatus.Message(OpenApiStatus.Success), result, requestId);

    public static OpenApiResponse<T> Fail(string code, string requestId = "", string? message = null)
        => new(code, message ?? OpenApiStatus.Message(code), default, requestId);
}

public sealed class OpenApiOptions
{
    public int TokenExpiresInSeconds { get; set; } = 7200;
    public List<OpenApiClientOptions> Clients { get; set; } = [];
}

public sealed class OpenApiClientOptions
{
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;

    /// <summary>SHA256 hex of the client secret. Never store the raw secret.</summary>
    public string ClientSecretHash { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;
    public List<string> Scopes { get; set; } = [];
}

public sealed record OpenApiPrincipal(string ClientId, string TenantId, IReadOnlyCollection<string> Scopes);

public static class OpenApiScopes
{
    public const string UserRead = "user:read";
    public const string UserWrite = "user:write";
    public const string OrganizationRead = "organization:read";
    public const string OrganizationWrite = "organization:write";

    public static readonly string[] All =
    [
        UserRead,
        UserWrite,
        OrganizationRead,
        OrganizationWrite
    ];
}

public static class OpenApiSecretHasher
{
    public static string ComputeHex(string secret)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();

    public static bool Matches(string secret, string expectedHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex))
        {
            return false;
        }

        var actual = ComputeHex(secret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(actual),
            Encoding.UTF8.GetBytes(expectedHex.ToLowerInvariant()));
    }
}

public sealed record OpenApiPageResult<T>(int Page, int PageSize, int Total, IReadOnlyList<T> Data);

public sealed record OpenApiUserResult(
    string Id,
    string UserName,
    string DisplayName,
    string? Email,
    string? PhoneNumber,
    string? ExternalId,
    DateTimeOffset? LockoutEnd,
    DateTimeOffset CreateTime);

public sealed record OpenApiCreateUserRequest(
    string Username,
    string DisplayName,
    string Password,
    string? Email,
    string? PhoneNumber,
    string? ExternalId);

public sealed record OpenApiUpdateUserRequest(
    string Id,
    string DisplayName,
    string? Email,
    string? PhoneNumber,
    string? ExternalId);

public sealed record OpenApiOrganizationResult(
    string Id,
    string Name,
    string Code,
    string? ExternalId,
    string? ParentId,
    string? Path);

public sealed record OpenApiCreateOrganizationRequest(string Name, string Code, string? ExternalId, string? ParentId);

public sealed record OpenApiUpdateOrganizationRequest(string Id, string Name, string? ExternalId);

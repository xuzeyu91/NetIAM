using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetIAM.Connectors.Abstractions;
using NetIAM.Connectors.Configuration;
using NetIAM.Connectors.Internal;
using NetIAM.Connectors.Models;

namespace NetIAM.Connectors.Providers;

internal static class CodeTokenPayloadSerializer
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>Email one-time-code connector (eiam-authentication-mail equivalent).</summary>
public sealed class MailAuthConnector(IAuthCodeStore codeStore, IAuthCodeDelivery delivery) : ICodeAuthConnector
{
    public ConnectorProviderType ProviderType => ConnectorProviderType.Mail;
    public AuthCodeChannel Channel => AuthCodeChannel.Mail;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var loginUrl = ConnectorConfig.OptionalString(
            config,
            "loginUrl",
            $"{request.CallbackBaseUri.TrimEnd('/')}/login/mail/{provider.Code}");
        var separator = loginUrl.Contains('?') ? '&' : '?';
        var url = $"{loginUrl}{separator}state={UrlEncoder.Default.Encode(request.State)}";
        if (!string.IsNullOrWhiteSpace(request.LoginHint))
        {
            url += $"&login_hint={UrlEncoder.Default.Encode(request.LoginHint)}";
        }

        return Task.FromResult(url);
    }

    public async Task SendCodeAsync(
        IdentityProviderSettings provider,
        string destination,
        CancellationToken cancellationToken = default)
    {
        ValidateDestination(destination);
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var lifetime = TimeSpan.FromSeconds(ConnectorConfig.OptionalInt(config, "codeLifetimeSeconds", 300));
        await codeStore.IssueAsync(provider.Code, destination, code, lifetime, cancellationToken);
        await delivery.SendAsync(Channel, destination, code, cancellationToken);
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var consumed = await codeStore.ConsumeAsync(provider.Code, callback.AuthorizationCode, cancellationToken)
            ?? throw new InvalidOperationException("Invalid or expired mail code.");
        if (!string.IsNullOrWhiteSpace(callback.LoginHint)
            && !string.Equals(consumed.Destination, callback.LoginHint, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Mail code was issued for a different destination.");
        }

        var payload = JsonSerializer.Serialize(new { destination = consumed.Destination, channel = "mail" });
        return new ExternalUserAccessToken(
            Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)),
            DateTimeOffset.UtcNow.AddMinutes(10));
    }

    public Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Deserialize<CodeTokenPayload>(
            Encoding.UTF8.GetString(Convert.FromBase64String(accessToken.AccessToken)),
            CodeTokenPayloadSerializer.Options)
            ?? throw new InvalidOperationException("Invalid mail code token payload.");
        var rawJson = JsonSerializer.Serialize(new { email = payload.Destination });
        return Task.FromResult(new ExternalUserProfile(
            payload.Destination,
            null,
            payload.Destination.Split('@').FirstOrDefault(),
            payload.Destination,
            null,
            null,
            rawJson));
    }

    private sealed record CodeTokenPayload(string Destination, string Channel);

    private static void ValidateDestination(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination) || !destination.Contains('@'))
        {
            throw new InvalidOperationException("A valid email address is required.");
        }
    }
}

/// <summary>SMS one-time-code connector (eiam-authentication-sms equivalent).</summary>
public sealed class SmsAuthConnector(IAuthCodeStore codeStore, IAuthCodeDelivery delivery) : ICodeAuthConnector
{
    public ConnectorProviderType ProviderType => ConnectorProviderType.Sms;
    public AuthCodeChannel Channel => AuthCodeChannel.Sms;

    public Task<string> BuildAuthorizeUrlAsync(
        IdentityProviderSettings provider,
        ExternalAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var loginUrl = ConnectorConfig.OptionalString(
            config,
            "loginUrl",
            $"{request.CallbackBaseUri.TrimEnd('/')}/login/sms/{provider.Code}");
        var separator = loginUrl.Contains('?') ? '&' : '?';
        var url = $"{loginUrl}{separator}state={UrlEncoder.Default.Encode(request.State)}";
        if (!string.IsNullOrWhiteSpace(request.LoginHint))
        {
            url += $"&login_hint={UrlEncoder.Default.Encode(request.LoginHint)}";
        }

        return Task.FromResult(url);
    }

    public async Task SendCodeAsync(
        IdentityProviderSettings provider,
        string destination,
        CancellationToken cancellationToken = default)
    {
        ValidateDestination(destination);
        var config = ConnectorConfig.ParseIdentityProvider(provider);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var lifetime = TimeSpan.FromSeconds(ConnectorConfig.OptionalInt(config, "codeLifetimeSeconds", 300));
        await codeStore.IssueAsync(provider.Code, destination, code, lifetime, cancellationToken);
        await delivery.SendAsync(Channel, destination, code, cancellationToken);
    }

    public async Task<ExternalUserAccessToken> ExchangeTokenAsync(
        IdentityProviderSettings provider,
        ExternalAuthCallback callback,
        CancellationToken cancellationToken = default)
    {
        var consumed = await codeStore.ConsumeAsync(provider.Code, callback.AuthorizationCode, cancellationToken)
            ?? throw new InvalidOperationException("Invalid or expired SMS code.");
        if (!string.IsNullOrWhiteSpace(callback.LoginHint)
            && !string.Equals(consumed.Destination, callback.LoginHint, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SMS code was issued for a different destination.");
        }

        var payload = JsonSerializer.Serialize(new { destination = consumed.Destination, channel = "sms" });
        return new ExternalUserAccessToken(
            Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)),
            DateTimeOffset.UtcNow.AddMinutes(10));
    }

    public Task<ExternalUserProfile> GetUserProfileAsync(
        IdentityProviderSettings provider,
        ExternalUserAccessToken accessToken,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Deserialize<CodeTokenPayload>(
            Encoding.UTF8.GetString(Convert.FromBase64String(accessToken.AccessToken)),
            CodeTokenPayloadSerializer.Options)
            ?? throw new InvalidOperationException("Invalid SMS code token payload.");
        var rawJson = JsonSerializer.Serialize(new { phoneNumber = payload.Destination });
        return Task.FromResult(new ExternalUserProfile(
            payload.Destination,
            null,
            payload.Destination,
            null,
            payload.Destination,
            null,
            rawJson));
    }

    private sealed record CodeTokenPayload(string Destination, string Channel);

    private static void ValidateDestination(string destination)
    {
        if (string.IsNullOrWhiteSpace(destination) || destination.Any(x => !char.IsDigit(x) && x is not '+' and not ' ' and not '-'))
        {
            throw new InvalidOperationException("A valid phone number is required.");
        }
    }
}

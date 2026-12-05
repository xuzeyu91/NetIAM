using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Distributed;
using NetIAM.Connectors.Abstractions;
using NetIAM.Domain.Enums;
using NetIAM.Infrastructure.Persistence;

namespace NetIAM.PortalApi.Services;

/// <summary>
/// Delivers mail/SMS one-time codes through configured SMTP/SMS gateways and keeps a short-lived
/// copy for local development when code exposure is explicitly enabled.
/// </summary>
public sealed class PortalAuthCodeDelivery(
    IDistributedCache cache,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration) : IAuthCodeDelivery
{
    public static string CacheKey(AuthCodeChannel channel, string destination)
        => $"netiam:portal:auth-code:{(int)channel}:{destination}";

    public async Task SendAsync(
        AuthCodeChannel channel,
        string destination,
        string code,
        CancellationToken cancellationToken = default)
    {
        await cache.SetStringAsync(
            CacheKey(channel, destination),
            code,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5) },
            cancellationToken);

        if (channel == AuthCodeChannel.Mail)
        {
            await SendMailAsync(destination, code, cancellationToken);
        }
        else
        {
            await SendSmsAsync(destination, code, cancellationToken);
        }
    }

    public Task<string?> PeekAsync(
        AuthCodeChannel channel,
        string destination,
        CancellationToken cancellationToken = default)
        => cache.GetStringAsync(CacheKey(channel, destination), cancellationToken);

    private async Task SendMailAsync(string destination, string code, CancellationToken cancellationToken)
    {
        var host = configuration["Mail:Smtp:Host"];
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        using var client = new System.Net.Mail.SmtpClient(host, configuration.GetValue<int>("Mail:Smtp:Port", 587))
        {
            EnableSsl = configuration.GetValue("Mail:Smtp:EnableSsl", true),
            Credentials = new System.Net.NetworkCredential(
                configuration["Mail:Smtp:User"] ?? string.Empty,
                configuration["Mail:Smtp:Password"] ?? string.Empty)
        };
        using var message = new System.Net.Mail.MailMessage(
            configuration["Mail:Smtp:From"] ?? "noreply@netiam.local",
            destination,
            "Your NetIAM sign-in code",
            $"Your sign-in code is {code}. It expires in 5 minutes.");
        await client.SendMailAsync(message, cancellationToken);
    }

    private async Task SendSmsAsync(string destination, string code, CancellationToken cancellationToken)
    {
        var url = configuration["Sms:Webhook:Url"];
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var payload = new Dictionary<string, string>
        {
            ["phoneNumber"] = destination,
            ["code"] = code,
            ["template"] = configuration["Sms:Webhook:Template"] ?? "NetIAM sign-in code: {code}"
        };
        using var client = httpClientFactory.CreateClient("netiam-sms");
        using var response = await client.PostAsJsonAsync(url, payload, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}

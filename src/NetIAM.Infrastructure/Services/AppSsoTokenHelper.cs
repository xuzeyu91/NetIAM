using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetIAM.Infrastructure.Services;

/// <summary>Pure helpers for app SSO token issuance and form-fill page generation.</summary>
public static class AppSsoTokenHelper
{
    public static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string BuildHs256Token(IReadOnlyDictionary<string, object> payload, string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("JWT SSO secret is required.");
        }

        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var body = Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload));
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.ASCII.GetBytes($"{header}.{body}"));
        return $"{header}.{body}.{Base64Url(signature)}";
    }

    public static bool VerifyHs256(string token, string secret)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
        var actual = Base64Url(expected);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual),
            Encoding.ASCII.GetBytes(parts[2]));
    }

    public static string BuildFormFillHtml(string targetUrl, IReadOnlyDictionary<string, string> fields)
    {
        if (string.IsNullOrWhiteSpace(targetUrl))
        {
            throw new InvalidOperationException("Form-fill SSO config requires targetUrl.");
        }

        var inputs = new StringBuilder();
        foreach (var field in fields)
        {
            inputs.Append("<input type=\"hidden\" name=\"")
                .Append(WebUtility.HtmlEncode(field.Key))
                .Append("\" value=\"")
                .Append(WebUtility.HtmlEncode(field.Value))
                .Append("\" />");
        }

        var encodedTarget = WebUtility.HtmlEncode(targetUrl);
        return $"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8" /><title>SSO Redirect</title></head>
            <body>
              <form id="sso-form" action="{encodedTarget}" method="post">
                {inputs}
                <noscript><button type="submit">Continue</button></noscript>
              </form>
              <script>document.getElementById('sso-form').submit();</script>
            </body>
            </html>
            """;
    }
}

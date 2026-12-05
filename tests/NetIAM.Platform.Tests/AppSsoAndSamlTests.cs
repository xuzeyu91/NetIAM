using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using NetIAM.Infrastructure.Services;

namespace NetIAM.Platform.Tests;

public sealed class AppSsoTokenHelperTests
{
    [Fact]
    public void BuildHs256Token_CanBeVerifiedWithSameSecret()
    {
        var payload = new Dictionary<string, object>
        {
            ["sub"] = "user-1",
            ["app_code"] = "erp",
            ["iat"] = 1000L
        };

        var token = AppSsoTokenHelper.BuildHs256Token(payload, "shared-secret");

        Assert.Equal(3, token.Split('.').Length);
        Assert.True(AppSsoTokenHelper.VerifyHs256(token, "shared-secret"));
        Assert.False(AppSsoTokenHelper.VerifyHs256(token, "other-secret"));
    }

    [Fact]
    public void VerifyHs256_RejectsTamperedPayload()
    {
        var token = AppSsoTokenHelper.BuildHs256Token(
            new Dictionary<string, object> { ["sub"] = "user-1" },
            "shared-secret");
        var parts = token.Split('.');
        var tampered = $"{parts[0]}.{parts[1]}X.{parts[2]}";

        Assert.False(AppSsoTokenHelper.VerifyHs256(tampered, "shared-secret"));
    }

    [Fact]
    public void BuildHs256Token_WithoutSecret_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AppSsoTokenHelper.BuildHs256Token(new Dictionary<string, object>(), string.Empty));
    }

    [Fact]
    public void BuildFormFillHtml_EncodesTargetAndFieldValues()
    {
        var html = AppSsoTokenHelper.BuildFormFillHtml(
            "https://app.example.com/login?next=/home&x=1",
            new Dictionary<string, string>
            {
                ["username"] = "alice\"><script>alert(1)</script>",
                ["token"] = "a+b/c="
            });

        Assert.Contains("action=\"https://app.example.com/login?next=/home&amp;x=1\"", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("name=\"token\"", html);
    }
}

public sealed class SamlLogoutMessageBuilderTests
{
    private const string Protocol = "urn:oasis:names:tc:SAML:2.0:protocol";
    private const string Assertion = "urn:oasis:names:tc:SAML:2.0:assertion";

    [Fact]
    public void BuildLogoutRequest_ContainsSubjectAndSessionIndex()
    {
        var request = SamlLogoutMessageBuilder.BuildLogoutRequest(
            "_req-1", "netiam:tenant:idp", "https://sp.example.com/slo",
            "urn:oasis:names:tc:SAML:1.1:nameid-format:unspecified",
            "alice", "session-1", "2026-01-01T00:00:00Z", Protocol, Assertion);

        Assert.Equal("LogoutRequest", request.Name.LocalName);
        Assert.Equal("_req-1", request.Attribute("ID")?.Value);
        Assert.Equal("session-1", request.Element(System.Xml.Linq.XNamespace.Get(Protocol) + "SessionIndex")?.Value);
        Assert.Equal("alice", request.Element(System.Xml.Linq.XNamespace.Get(Assertion) + "NameID")?.Value);
    }

    [Fact]
    public void BuildLogoutResponse_ContainsInResponseToAndSuccessStatus()
    {
        var response = SamlLogoutMessageBuilder.BuildLogoutResponse(
            "_resp-1", "netiam:tenant:idp", "https://sp.example.com/slo",
            "_req-1", "urn:oasis:names:tc:SAML:2.0:status:Success",
            "2026-01-01T00:00:00Z", Protocol, Assertion);

        Assert.Equal("_req-1", response.Attribute("InResponseTo")?.Value);
        var status = response.Element(System.Xml.Linq.XNamespace.Get(Protocol) + "Status");
        Assert.NotNull(status);
        var statusCode = status.Element(System.Xml.Linq.XNamespace.Get(Protocol) + "StatusCode");
        Assert.NotNull(statusCode);
        Assert.Equal("urn:oasis:names:tc:SAML:2.0:status:Success", statusCode.Attribute("Value")?.Value);
    }

    [Fact]
    public void EncodeSigned_ProducesSignedXmlThatPassesSignatureCheck()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=NetIAM Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var message = SamlLogoutMessageBuilder.BuildLogoutRequest(
            "_req-2", "netiam:tenant:idp", "https://sp.example.com/slo",
            "urn:oasis:names:tc:SAML:1.1:nameid-format:unspecified",
            "alice", null, "2026-01-01T00:00:00Z", Protocol, Assertion);

        var encoded = SamlLogoutMessageBuilder.EncodeSigned(message, "LogoutRequest", Protocol, certificate);
        var xml = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(xml);

        var signature = document.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)
            .OfType<XmlElement>()
            .Single();
        var signedXml = new SignedXml(document);
        signedXml.LoadXml(signature);

        Assert.True(signedXml.CheckSignature(certificate, true));
    }
}

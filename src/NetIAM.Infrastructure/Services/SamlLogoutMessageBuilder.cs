using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace NetIAM.Infrastructure.Services;

/// <summary>Pure builders for SAML 2.0 Single Logout messages.</summary>
public static class SamlLogoutMessageBuilder
{
    public static XElement BuildLogoutRequest(
        string requestId,
        string issuer,
        string destination,
        string nameIdFormat,
        string nameId,
        string? sessionIndex,
        string issueInstant,
        string protocolNamespace,
        string assertionNamespace)
    {
        var samlp = XNamespace.Get(protocolNamespace);
        var saml = XNamespace.Get(assertionNamespace);
        var request = new XElement(samlp + "LogoutRequest",
            new XAttribute("ID", requestId),
            new XAttribute("Version", "2.0"),
            new XAttribute("IssueInstant", issueInstant),
            new XAttribute("Destination", destination),
            new XElement(saml + "Issuer", issuer),
            new XElement(saml + "NameID", new XAttribute("Format", nameIdFormat), nameId));
        if (!string.IsNullOrWhiteSpace(sessionIndex))
        {
            request.Add(new XElement(samlp + "SessionIndex", sessionIndex));
        }

        return request;
    }

    public static XElement BuildLogoutResponse(
        string responseId,
        string issuer,
        string destination,
        string? inResponseTo,
        string statusCode,
        string issueInstant,
        string protocolNamespace,
        string assertionNamespace)
    {
        var samlp = XNamespace.Get(protocolNamespace);
        var saml = XNamespace.Get(assertionNamespace);
        return new XElement(samlp + "LogoutResponse",
            new XAttribute("ID", responseId),
            new XAttribute("Version", "2.0"),
            new XAttribute("IssueInstant", issueInstant),
            new XAttribute("Destination", destination),
            string.IsNullOrWhiteSpace(inResponseTo) ? null : new XAttribute("InResponseTo", inResponseTo),
            new XElement(saml + "Issuer", issuer),
            new XElement(samlp + "Status",
                new XElement(samlp + "StatusCode", new XAttribute("Value", statusCode))));
    }

    public static string EncodeSigned(
        XElement payload,
        string elementName,
        string namespaceUri,
        X509Certificate2 signingCertificate)
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(new XDocument(new XDeclaration("1.0", "utf-8", "yes"), payload).ToString(SaveOptions.DisableFormatting));

        var element = document.GetElementsByTagName(elementName, namespaceUri)
            .OfType<XmlElement>()
            .FirstOrDefault()
            ?? throw new InvalidOperationException($"SAML {elementName} node not found.");
        var id = element.GetAttribute("ID");
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidOperationException($"SAML {elementName} ID is required for signing.");
        }

        using var key = signingCertificate.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("SAML signing certificate private key not available.");
        var signedXml = new SignedXml(element) { SigningKey = key };
        signedXml.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signedXml.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;

        var reference = new Reference($"#{id}") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigExcC14NTransform());
        signedXml.AddReference(reference);

        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoX509Data(signingCertificate));
        signedXml.KeyInfo = keyInfo;
        signedXml.ComputeSignature();
        element.InsertAfter(document.ImportNode(signedXml.GetXml(), true), element.FirstChild);

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(document.OuterXml));
    }

    public static string BuildAutoPostForm(
        string targetUrl,
        string messageParameter,
        string message,
        string relayState,
        string title)
        => $"""
           <!doctype html>
           <html>
           <head><meta charset="utf-8"><title>{System.Net.WebUtility.HtmlEncode(title)}</title></head>
           <body onload="document.forms[0].submit()">
             <form method="post" action="{System.Net.WebUtility.HtmlEncode(targetUrl)}">
               <input type="hidden" name="{messageParameter}" value="{System.Net.WebUtility.HtmlEncode(message)}" />
               <input type="hidden" name="RelayState" value="{System.Net.WebUtility.HtmlEncode(relayState)}" />
               <noscript><button type="submit">Continue</button></noscript>
             </form>
           </body>
           </html>
           """;
}

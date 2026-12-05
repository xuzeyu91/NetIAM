namespace NetIAM.Connectors.Configuration;

/// <summary>Provider-agnostic identity provider settings. The JSON shape is connector specific.</summary>
public sealed record IdentityProviderSettings(string Code, string ConfigJson = "{}");

/// <summary>Provider-agnostic identity source (directory) settings. The JSON shape is connector specific.</summary>
public sealed record IdentitySourceSettings(string Code, string BasicConfigJson = "{}");

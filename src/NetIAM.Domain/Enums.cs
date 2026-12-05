namespace NetIAM.Domain.Enums;

public enum ExternalProviderType
{
    DingTalk = 1,
    Feishu = 2,
    WeCom = 3,
    Alipay = 4,
    Gitee = 5,
    GitHub = 6,
    Mail = 7,
    QQ = 8,
    Sms = 9,
    WeChat = 10
}

public enum IdentitySourceProviderType
{
    DingTalk = 1,
    Feishu = 2,
    WeCom = 3
}

public enum SubjectType
{
    User = 1,
    Group = 2,
    Organization = 3
}

public enum SyncStatus
{
    Success = 1,
    Partial = 2,
    Failed = 3
}

public enum DataOriginType
{
    Local = 1,
    DingTalk = 2,
    Feishu = 3,
    WeCom = 4,
    Alipay = 5,
    Gitee = 6,
    GitHub = 7,
    Mail = 8,
    QQ = 9,
    Sms = 10,
    WeChat = 11
}

public enum PermissionGrantEffect
{
    Allow = 1,
    Deny = 2
}

public enum SamlBindingType
{
    HttpPost = 1,
    HttpRedirect = 2
}

public enum AppSsoMode
{
    Oidc = 1,
    Jwt = 2,
    FormFill = 3
}

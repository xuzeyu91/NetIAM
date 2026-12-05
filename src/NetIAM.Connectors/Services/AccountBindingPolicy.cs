namespace NetIAM.Connectors.Services;

/// <summary>Outcome of resolving an external identity to a local IAM account.</summary>
public enum ConnectorBindingStatus
{
    Bound = 1,
    AutoBound = 2,
    PendingBinding = 3
}

/// <summary>
/// eIAM-style account binding policy. Persistence is the caller's responsibility; this policy
/// only decides which outcome applies given the existing binding and the auto-link candidate.
/// </summary>
public static class AccountBindingPolicy
{
    public static ConnectorBindingStatus Resolve(string? boundUserId, string? matchedUserId)
    {
        if (!string.IsNullOrWhiteSpace(boundUserId))
        {
            return ConnectorBindingStatus.Bound;
        }

        return string.IsNullOrWhiteSpace(matchedUserId)
            ? ConnectorBindingStatus.PendingBinding
            : ConnectorBindingStatus.AutoBound;
    }
}

using System.Text.Json;
using NetIAM.Connectors.Models;

namespace NetIAM.Connectors.Internal;

/// <summary>Shared local-development helpers: mock directory data and credential checks.</summary>
internal static class DirectoryMockData
{
    public static bool UseMock(JsonElement config)
    {
        return ConnectorConfig.OptionalBoolean(config, "useMock", false);
    }

    public static bool HasAll(JsonElement config, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(ConnectorConfig.OptionalString(config, key)))
            {
                return false;
            }
        }

        return true;
    }

    public static bool HasFirstAndAny(JsonElement config, string first, params string[] others)
    {
        if (string.IsNullOrWhiteSpace(ConnectorConfig.OptionalString(config, first)))
        {
            return false;
        }

        foreach (var key in others)
        {
            if (!string.IsNullOrWhiteSpace(ConnectorConfig.OptionalString(config, key)))
            {
                return true;
            }
        }

        return false;
    }

    public static IReadOnlyCollection<DirectoryOrganizationSnapshot> ReadOrganizations(JsonElement config)
    {
        if (!config.TryGetProperty("mockOrganizations", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<DirectoryOrganizationSnapshot>();
        foreach (var node in nodes.EnumerateArray())
        {
            result.Add(new DirectoryOrganizationSnapshot(
                node.GetProperty("externalId").GetString() ?? string.Empty,
                node.GetProperty("name").GetString() ?? string.Empty,
                node.TryGetProperty("parentExternalId", out var parent) ? parent.GetString() : null));
        }

        return result;
    }

    public static IReadOnlyCollection<DirectoryUserSnapshot> ReadUsers(JsonElement config)
    {
        if (!config.TryGetProperty("mockUsers", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<DirectoryUserSnapshot>();
        foreach (var node in nodes.EnumerateArray())
        {
            result.Add(new DirectoryUserSnapshot(
                node.GetProperty("externalId").GetString() ?? string.Empty,
                node.GetProperty("username").GetString() ?? string.Empty,
                node.GetProperty("displayName").GetString() ?? string.Empty,
                node.TryGetProperty("email", out var email) ? email.GetString() : null,
                node.TryGetProperty("mobile", out var mobile) ? mobile.GetString() : null,
                node.TryGetProperty("departmentExternalId", out var department) ? department.GetString() : null));
        }

        return result;
    }
}

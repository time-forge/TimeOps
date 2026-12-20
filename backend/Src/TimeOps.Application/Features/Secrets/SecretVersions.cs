using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.Application.Features.Secrets;

/// <summary>Which secret a run applied for a name: its group and version.</summary>
public sealed record AppliedSecret(
    [property: JsonPropertyName(AppliedSecret.GroupField)] Guid GroupId,
    [property: JsonPropertyName(AppliedSecret.VersionField)] int Version)
{
    public const string GroupField = "group";
    public const string VersionField = "version";
}

/// <summary>
/// The secrets a run applied (<c>application_runs.secret_versions</c>: JSON name → <c>{ group, version }</c>). Runs from
/// before variable groups stored name → version; those read as the workspace's default group (whose id is the workspace id).
/// </summary>
public static class SecretVersions
{
    public static IReadOnlyDictionary<string, AppliedSecret> Read(string? json, Guid workspaceId)
    {
        var result = new Dictionary<string, AppliedSecret>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(json)) return result;
        using var document = JsonDocument.Parse(json);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            result[entry.Name] = entry.Value.ValueKind == JsonValueKind.Number
                ? new AppliedSecret(workspaceId, entry.Value.GetInt32())
                : new AppliedSecret(entry.Value.GetProperty(AppliedSecret.GroupField).GetGuid(), entry.Value.GetProperty(AppliedSecret.VersionField).GetInt32());
        }
        return result;
    }

    public static string Write(IReadOnlyDictionary<string, AppliedSecret> applied) =>
        JsonSerializer.Serialize(applied.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value));
}

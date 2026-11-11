using System.Text.Json;

namespace TimeOps.Application.Features.Secrets;

/// <summary>The secret versions a run applied (<c>application_runs.secret_versions</c>: JSON name → version).</summary>
public static class SecretVersions
{
    public static IReadOnlyDictionary<string, int> Read(string? json) =>
        string.IsNullOrEmpty(json) ? new Dictionary<string, int>() : JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? [];

    public static string Write(IReadOnlyDictionary<string, int> versions) =>
        JsonSerializer.Serialize(versions.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value));
}

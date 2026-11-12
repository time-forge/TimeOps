using TimeOps.Application.Features.Secrets;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.Apps;

/// <summary>The workspace secrets an application references, and whether its last apply used their current values.</summary>
public static class AppSecretReferences
{
    private const int MaxSuggestionDistance = 3;

    /// <summary>Names referenced by the values (any source), the YAML (YAML sources) and the managed Secret. Sources are already validated.</summary>
    public static IReadOnlyList<string> Collect(AppSourceType sourceType, string? yaml, string? valuesYaml, IReadOnlyList<string> managedKeys)
    {
        var names = new SortedSet<string>(managedKeys, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(valuesYaml)) names.UnionWith(SecretPlaceholders.ScanValues(valuesYaml).Names);
        if (sourceType == AppSourceType.Yaml && !string.IsNullOrWhiteSpace(yaml)) names.UnionWith(SecretPlaceholders.ScanManifests(ManifestParser.Parse(yaml)).Names);
        return [.. names];
    }

    /// <summary>The existing name closest to <paramref name="missing"/> (edit distance ≤ 3), if any.</summary>
    public static string? Suggest(string missing, IEnumerable<string> existing) =>
        existing.Select(name => (Name: name, Distance: Distance(missing, name)))
            .Where(c => c.Distance <= MaxSuggestionDistance).OrderBy(c => c.Distance).ThenBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => c.Name).FirstOrDefault();

    /// <summary>
    /// True when the application was applied and its last successful apply used another secret for a referenced name
    /// (another version, or another group after attaching, removing or reordering groups), did not use a referenced
    /// secret yet, or used one it no longer references.
    /// </summary>
    public static bool Changed(IReadOnlyList<string> refs, AppRun? lastApply, IReadOnlyDictionary<string, AppliedSecret> current)
    {
        if (lastApply is null) return false;
        var applied = SecretVersions.Read(lastApply.SecretVersionsJson, lastApply.WorkspaceId);
        return refs.Any(r => !applied.TryGetValue(r, out var used) || !current.TryGetValue(r, out var now) || used != now)
               || applied.Keys.Any(k => !refs.Contains(k, StringComparer.Ordinal));
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var previous = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var current = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = current;
            }
        }
        return row[b.Length];
    }
}

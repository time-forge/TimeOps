using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.Variables;

/// <summary>The workspace variables an application references, and whether its last apply used their current values.</summary>
public static class VariableReferences
{
    /// <summary>Names referenced by the values (any source) and the YAML (YAML sources). Sources are already validated.</summary>
    public static IReadOnlyList<string> Collect(AppSourceType sourceType, string? yaml, string? valuesYaml)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(valuesYaml)) names.UnionWith(SecretPlaceholders.ScanValues(valuesYaml).Variables);
        if (sourceType == AppSourceType.Yaml && !string.IsNullOrWhiteSpace(yaml))
            names.UnionWith(SecretPlaceholders.ScanManifests(ManifestParser.Parse(yaml)).Variables);
        return [.. names];
    }

    /// <summary>
    /// True when the application was applied and its last successful apply used another value or group for a referenced
    /// name, did not use a referenced variable yet, or used one it no longer references. Compared on the value: saving the
    /// same value again is not a change.
    /// </summary>
    /// <param name="applied">The application has a successful apply.</param>
    /// <param name="appliedJson">What that apply recorded.</param>
    public static bool Changed(IReadOnlyList<string> refs, bool applied, string? appliedJson, IReadOnlyDictionary<string, AppliedVariable> current)
    {
        if (!applied) return false;
        var used = VariableValues.Read(appliedJson);
        return refs.Any(r => !used.TryGetValue(r, out var then) || !current.TryGetValue(r, out var now) || then != now)
               || used.Keys.Any(k => !refs.Contains(k, StringComparer.Ordinal));
    }
}

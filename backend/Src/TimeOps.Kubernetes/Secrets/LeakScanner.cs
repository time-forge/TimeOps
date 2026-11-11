using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>
/// Finds secret-store values that a render placed outside Secret data (an env value, a ConfigMap, an annotation…):
/// anyone who can read those objects sees them. Reports object and secret names, never values.
/// </summary>
public static class LeakScanner
{
    private const string DataField = "data";
    private const string StringDataField = "stringData";

    public static IReadOnlyList<(string Object, string SecretName)> Find(IReadOnlyList<Manifest> manifests, IReadOnlyDictionary<string, string> namedValues)
    {
        var candidates = namedValues.Where(p => p.Value.Length >= ValueMask.MinLength).ToList();
        var found = new SortedSet<(string, string)>();
        if (candidates.Count == 0) return [];
        foreach (var manifest in manifests)
        {
            var secret = manifest.Kind == KnownKinds.Secret && manifest.Group == KnownKinds.CoreGroup;
            foreach (var (field, node) in manifest.Body)
            {
                if (secret && field is DataField or StringDataField) continue;
                foreach (var text in Strings(node))
                foreach (var (name, value) in candidates)
                    if (text.Contains(value, StringComparison.Ordinal))
                        found.Add(($"{manifest.Kind}/{manifest.Name}", name));
            }
        }
        return [.. found];
    }

    private static IEnumerable<string> Strings(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj)
                {
                    yield return key;
                    foreach (var text in Strings(child)) yield return text;
                }
                break;
            case JsonArray array:
                foreach (var child in array)
                foreach (var text in Strings(child))
                    yield return text;
                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                yield return text;
                break;
        }
    }
}

using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Apply;

/// <summary>
/// Field paths that differ between the live object and the dry-run result (<c>spec.replicas</c>,
/// <c>containers[0].image</c>). Paths only, never values. Server-set metadata, <c>status</c> and the revision annotation
/// are ignored (they change on every apply).
/// </summary>
public static class ObjectDiff
{
    private const string StatusField = "status";
    private static readonly HashSet<string> IgnoredMetadata =
        ["managedFields", "resourceVersion", "generation", "uid", "creationTimestamp", "selfLink"];

    public static IReadOnlyList<string> Changes(JsonObject live, JsonObject desired)
    {
        var changes = new List<string>();
        Compare(Strip(live), Strip(desired), "", changes);
        return changes;
    }

    private static JsonObject Strip(JsonObject source)
    {
        var copy = (JsonObject)source.DeepClone();
        copy.Remove(StatusField);
        if (copy[Manifest.MetadataField] is JsonObject metadata)
        {
            foreach (var field in IgnoredMetadata) metadata.Remove(field);
            if (metadata[Manifest.AnnotationsField] is JsonObject annotations)
            {
                annotations.Remove(Ownership.RevisionAnnotation);
                if (annotations.Count == 0) metadata.Remove(Manifest.AnnotationsField);
            }
        }
        return copy;
    }

    private static void Compare(JsonNode? a, JsonNode? b, string path, List<string> changes)
    {
        switch (a, b)
        {
            case (JsonObject x, JsonObject y):
                foreach (var key in x.Select(p => p.Key).Union(y.Select(p => p.Key)).Order(StringComparer.Ordinal))
                    Compare(x[key], y[key], path.Length == 0 ? key : $"{path}.{key}", changes);
                break;
            case (JsonArray x, JsonArray y):
                for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
                    Compare(i < x.Count ? x[i] : null, i < y.Count ? y[i] : null, $"{path}[{i}]", changes);
                break;
            default:
                if (!JsonNode.DeepEquals(a, b)) changes.Add(path);
                break;
        }
    }
}

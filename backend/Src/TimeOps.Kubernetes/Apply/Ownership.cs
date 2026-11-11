using System.Globalization;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Apply;

/// <summary>Marks objects as owned by an application: label <c>timeops.io/app</c>, annotation <c>timeops.io/revision</c>.</summary>
public static class Ownership
{
    public const string AppLabel = "timeops.io/app";
    public const string RevisionAnnotation = "timeops.io/revision";

    public static void Stamp(JsonObject body, Guid appId, int revision)
    {
        var metadata = (JsonObject)body[Manifest.MetadataField]!;
        Map(metadata, Manifest.LabelsField)[AppLabel] = appId.ToString();
        Map(metadata, Manifest.AnnotationsField)[RevisionAnnotation] = revision.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The owning application id from the label, or null when the object is not TimeOps-managed.</summary>
    public static string? OwnerOf(JsonObject live) => (string?)live[Manifest.MetadataField]?[Manifest.LabelsField]?[AppLabel];

    private static JsonObject Map(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject map) return map;
        var created = new JsonObject();
        parent[name] = created;
        return created;
    }
}

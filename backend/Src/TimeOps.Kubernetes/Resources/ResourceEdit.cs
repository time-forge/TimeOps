using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>The edited YAML cannot replace the object; the message is user-facing and quotes no values.</summary>
public sealed class ResourceEditException(string message) : Exception(message);

/// <summary>Turns YAML edited in the UI into the body of a conditional replace (<c>PUT</c>).</summary>
public static class ResourceEdit
{
    /// <param name="live">The object as the cluster has it now (unsanitized; only its last-applied annotation is reused).</param>
    /// <exception cref="ResourceEditException">Not one document, or kind / name / namespace changed.</exception>
    public static JsonObject Prepare(ResourceKind kind, string? ns, string name, string yaml, string resourceVersion, JsonObject live)
    {
        IReadOnlyList<Manifest> documents;
        try
        {
            documents = ManifestParser.Parse(yaml);
        }
        catch (ManifestFormatException error)
        {
            throw new ResourceEditException(error.Message);
        }
        if (documents.Count != 1) throw new ResourceEditException("The YAML must hold exactly one object.");
        var edited = documents[0];
        if (edited.ApiVersion != kind.ApiVersion || edited.Kind != kind.Kind)
            throw new ResourceEditException($"apiVersion and kind must stay {kind.ApiVersion} {kind.Kind}.");
        if (edited.Name != name) throw new ResourceEditException($"metadata.name must stay '{name}'.");
        if (kind.Namespaced && edited.Namespace is not null && edited.Namespace != ns)
            throw new ResourceEditException($"metadata.namespace must stay '{ns}'.");

        var body = (JsonObject)edited.Body.DeepClone();
        var metadata = (JsonObject)body[Manifest.MetadataField]!;
        if (kind.Namespaced) metadata[Manifest.NamespaceField] = ns;
        metadata[ResourceSanitizer.ResourceVersionField] = resourceVersion;
        metadata.Remove(ResourceSanitizer.ManagedFieldsField);
        // The editor never shows last-applied: keep the cluster's copy so a later client-side `kubectl apply` still works.
        if ((string?)live[Manifest.MetadataField]?[Manifest.AnnotationsField]?[ResourceSanitizer.LastAppliedAnnotation] is { } lastApplied)
        {
            if (metadata[Manifest.AnnotationsField] is not JsonObject annotations)
                metadata[Manifest.AnnotationsField] = annotations = new JsonObject();
            annotations[ResourceSanitizer.LastAppliedAnnotation] = lastApplied;
        }
        else if (metadata[Manifest.AnnotationsField] is JsonObject annotations)
        {
            annotations.Remove(ResourceSanitizer.LastAppliedAnnotation);
        }
        // Status is owned by the server (a PUT ignores it for kinds with a status subresource): send the live one.
        body.Remove(ResourceSanitizer.StatusField);
        if (live[ResourceSanitizer.StatusField] is { } status) body[ResourceSanitizer.StatusField] = status.DeepClone();
        return body;
    }
}

using System.Text.Json.Nodes;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>Helm hook phases TimeOps understands (<c>helm.sh/hook</c>); other hooks are treated as normal objects.</summary>
public enum HookPhase
{
    PreInstall,
    PreUpgrade,
    PostInstall,
    PostUpgrade,
    Test,
}

/// <summary>
/// One Kubernetes object from a render: its identity and its full body as JSON (unknown fields and CRD content kept).
/// <see cref="Group"/> is empty for the core API (<c>v1</c>).
/// </summary>
public sealed record Manifest(string ApiVersion, string Kind, string Name, string? Namespace, JsonObject Body, HookPhase? Hook)
{
    public const string MetadataField = "metadata";
    public const string NameField = "name";
    public const string NamespaceField = "namespace";
    public const string AnnotationsField = "annotations";
    public const string LabelsField = "labels";

    public string Group => ApiVersion.Contains('/') ? ApiVersion[..ApiVersion.IndexOf('/')] : "";

    public string Version => ApiVersion.Contains('/') ? ApiVersion[(ApiVersion.IndexOf('/') + 1)..] : ApiVersion;

    /// <summary>Identity across renders: group/kind/namespace/name.</summary>
    public string Key => $"{Group}/{Kind}/{Namespace}/{Name}";
}

/// <summary>A manifest that cannot be used; the message names the document (1-based).</summary>
public sealed class ManifestFormatException(string message, Exception? inner = null) : Exception(message, inner);

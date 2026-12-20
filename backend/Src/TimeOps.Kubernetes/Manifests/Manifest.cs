using System.Text.Json.Nodes;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>
/// The events of a Helm hook (<c>helm.sh/hook</c>, comma-separated, so several at once). An object with the annotation is
/// a hook, never a normal object: it runs only on the events TimeOps handles (install, upgrade) and is skipped otherwise
/// (test, delete, rollback, unknown).
/// </summary>
[Flags]
public enum HookPhase
{
    PreInstall = 1,
    PreUpgrade = 2,
    PostInstall = 4,
    PostUpgrade = 8,
    Test = 16,
    /// <summary><c>pre-delete</c> / <c>post-delete</c>: Helm runs them on uninstall only.</summary>
    Delete = 32,
    /// <summary><c>pre-rollback</c> / <c>post-rollback</c>.</summary>
    Rollback = 64,
    /// <summary>A value Helm 3 does not know (e.g. Helm 2's <c>crd-install</c>): never run, as Helm does.</summary>
    Other = 128,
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

    /// <summary>
    /// Keys of a ConfigMap's or Secret's <c>data</c> / <c>stringData</c> whose workspace variable references TimeOps replaced
    /// itself, with the values written there. Null = none (a variable that went through helm is not known here).
    /// </summary>
    public IReadOnlyDictionary<string, string>? VariableKeys { get; init; }

    public string Group => ApiVersion.Contains('/') ? ApiVersion[..ApiVersion.IndexOf('/')] : "";

    public string Version => ApiVersion.Contains('/') ? ApiVersion[(ApiVersion.IndexOf('/') + 1)..] : ApiVersion;

    /// <summary>Identity across renders: group/kind/namespace/name.</summary>
    public string Key => $"{Group}/{Kind}/{Namespace}/{Name}";
}

/// <summary>A manifest that cannot be used; the message names the document (1-based).</summary>
public sealed class ManifestFormatException(string message, Exception? inner = null) : Exception(message, inner);

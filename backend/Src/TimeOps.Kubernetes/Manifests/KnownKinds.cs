namespace TimeOps.Kubernetes.Manifests;

/// <summary>Kinds the applier treats specially.</summary>
public static class KnownKinds
{
    public const string CoreGroup = "";
    public const string CoreVersion = "v1";
    public const string Namespace = "Namespace";
    public const string Secret = "Secret";
    public const string ApiExtensionsGroup = "apiextensions.k8s.io";
    public const string CustomResourceDefinition = "CustomResourceDefinition";

    public static bool IsNamespace(string group, string kind) => group == CoreGroup && kind == Namespace;

    public static bool IsCrd(string group, string kind) => group == ApiExtensionsGroup && kind == CustomResourceDefinition;

    /// <summary>Never pruned or uninstalled: deleting them deletes data (every object in a namespace, every custom resource).</summary>
    public static bool IsNeverDeleted(string group, string kind) => IsNamespace(group, kind) || IsCrd(group, kind);

    /// <summary>"Deployment apps/web", "Namespace apps": how objects appear in logs and errors.</summary>
    public static string Display(string kind, string? ns, string name) => ns is null ? $"{kind} {name}" : $"{kind} {ns}/{name}";
}

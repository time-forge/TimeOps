namespace TimeOps.Kubernetes.Discovery;

/// <summary>Where a kind lives in the API: group (empty for core), version, plural resource name, scope.</summary>
public sealed record ResourceRef(string Group, string Version, string Plural, bool Namespaced);

/// <summary>The cluster does not serve the kind (missing CRD, wrong apiVersion).</summary>
public sealed class UnknownKindException(string apiVersion, string kind)
    : Exception($"the cluster does not serve {apiVersion} {kind}")
{
    public string ApiVersion { get; } = apiVersion;

    public string Kind { get; } = kind;
}

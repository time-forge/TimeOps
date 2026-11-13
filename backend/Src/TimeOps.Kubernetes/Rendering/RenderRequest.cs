using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Rendering;

public enum ChartSourceType
{
    HelmRepo,
    Oci,
    Yaml,

    /// <summary>A chart directory on disk (<see cref="RenderRequest.Chart"/> = its path), e.g. fetched from Git by the caller.</summary>
    LocalChart,
}

/// <summary>
/// What to render. <see cref="HelmRepo"/>: <see cref="RepoUrl"/> + <see cref="Chart"/> + <see cref="Version"/>;
/// <see cref="Oci"/>: <see cref="Chart"/> is the <c>oci://</c> reference; <see cref="Yaml"/>: plain manifests.
/// <see cref="KubeVersion"/> (the cluster's, e.g. <c>v1.37.1</c>) makes <c>.Capabilities</c> match the cluster.
/// <see cref="SensitiveValues"/> (resolved workspace secrets) are masked in helm's error output before it is shortened.
/// <see cref="ValueFiles"/> (full paths, checked by the caller) are applied in order before <see cref="ValuesYaml"/>,
/// which therefore wins.
/// </summary>
public sealed record RenderRequest(
    ChartSourceType Source,
    string ReleaseName,
    string Namespace,
    string? RepoUrl,
    string? Chart,
    string? Version,
    string? ValuesYaml,
    string? Yaml,
    string? KubeVersion,
    IReadOnlyCollection<string>? SensitiveValues = null,
    IReadOnlyList<string>? ValueFiles = null);

public sealed record RenderResult(IReadOnlyList<Manifest> Manifests, string? HelmVersion = null);

/// <summary>Rendering failed (helm error, timeout, unusable output). The message never contains values.</summary>
public sealed class RenderException(string message, Exception? inner = null) : Exception(message, inner);

public interface IManifestRenderer
{
    Task<RenderResult> RenderAsync(RenderRequest request, CancellationToken ct);
}

using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>Current CPU (millicores) and memory (bytes) of a pod or node.</summary>
public sealed record ResourceUsage(long CpuMillicores, long MemoryBytes);

/// <summary>
/// Usage from metrics-server (<c>metrics.k8s.io/v1beta1</c>, bundled with k3s). Optional: when the API is missing or
/// fails (404, 503, no permission), the reads return null and lists show no usage.
/// </summary>
public static class ResourceMetrics
{
    private const string Base = "/apis/metrics.k8s.io/v1beta1";
    private const string PodsSegment = "/pods";
    private const string NodesSegment = "/nodes";
    private const string NamespacesSegment = "/namespaces/";
    private const string ContainersField = "containers";
    private const string UsageField = "usage";
    private const string CpuField = "cpu";
    private const string MemoryField = "memory";

    /// <summary>Pod usage by <see cref="PodKey"/> (sum of its containers); null when metrics are unavailable.</summary>
    public static async Task<IReadOnlyDictionary<string, ResourceUsage>?> PodsAsync(KubeRest rest, string? ns, CancellationToken ct)
    {
        var path = Base + (ns is null ? "" : NamespacesSegment + Uri.EscapeDataString(ns)) + PodsSegment;
        var items = await ReadAsync(rest, path, ct).ConfigureAwait(false);
        if (items is null) return null;
        var result = new Dictionary<string, ResourceUsage>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            long cpu = 0, memory = 0;
            foreach (var container in item[ContainersField]?.AsArray() ?? [])
            {
                cpu += Quantities.Millicores((string?)container?[UsageField]?[CpuField]) ?? 0;
                memory += Quantities.Bytes((string?)container?[UsageField]?[MemoryField]) ?? 0;
            }
            var metadata = item[Manifest.MetadataField];
            result[PodKey((string?)metadata?[Manifest.NamespaceField], (string?)metadata?[Manifest.NameField] ?? "")] = new ResourceUsage(cpu, memory);
        }
        return result;
    }

    /// <summary>Node usage by node name; null when metrics are unavailable.</summary>
    public static async Task<IReadOnlyDictionary<string, ResourceUsage>?> NodesAsync(KubeRest rest, CancellationToken ct)
    {
        var items = await ReadAsync(rest, Base + NodesSegment, ct).ConfigureAwait(false);
        if (items is null) return null;
        var result = new Dictionary<string, ResourceUsage>(StringComparer.Ordinal);
        foreach (var item in items)
            result[(string?)item[Manifest.MetadataField]?[Manifest.NameField] ?? ""] = new ResourceUsage(
                Quantities.Millicores((string?)item[UsageField]?[CpuField]) ?? 0, Quantities.Bytes((string?)item[UsageField]?[MemoryField]) ?? 0);
        return result;
    }

    public static string PodKey(string? ns, string name) => $"{ns}/{name}";

    private static async Task<IReadOnlyList<JsonObject>?> ReadAsync(KubeRest rest, string path, CancellationToken ct)
    {
        try
        {
            var (items, _) = await rest.ListAsync(path, ResourceKinds.ListCap, ct).ConfigureAwait(false);
            return items;
        }
        catch (KubeApiException)
        {
            return null;   // metrics-server missing (404 / 503) or not allowed (403)
        }
    }
}

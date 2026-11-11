using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Discovery;

/// <summary>
/// Resolves apiVersion + kind to a REST resource through the discovery endpoints (<c>/api/v1</c>,
/// <c>/apis/{group}/{version}</c>), cached per group/version for the session's lifetime.
/// </summary>
public sealed class ResourceDiscovery
{
    private const string CorePath = "/api/";
    private const string GroupPath = "/apis/";
    private const char GroupSeparator = '/';
    private const char SubresourceSeparator = '/';

    private readonly KubeRest _rest;
    private readonly ConcurrentDictionary<string, Task<IReadOnlyDictionary<string, ResourceRef>?>> _cache = new(StringComparer.Ordinal);

    internal ResourceDiscovery(KubeRest rest) => _rest = rest;

    public async Task<ResourceRef> ResolveAsync(string apiVersion, string kind, CancellationToken ct)
    {
        IReadOnlyDictionary<string, ResourceRef>? resources;
        try
        {
            resources = await _cache.GetOrAdd(apiVersion, v => LoadAsync(v, ct)).ConfigureAwait(false);
        }
        catch
        {
            _cache.TryRemove(apiVersion, out _);   // a failed lookup (403, network) is retried next time
            throw;
        }
        if (resources is null)
            _cache.TryRemove(apiVersion, out _);   // not served (yet): a CRD applied later may add it
        return resources is not null && resources.TryGetValue(kind, out var resource)
            ? resource
            : throw new UnknownKindException(apiVersion, kind);
    }

    /// <summary>Forgets cached discovery (after CRDs were applied, new kinds may exist).</summary>
    public void Invalidate() => _cache.Clear();

    /// <summary>Sets the app namespace on namespaced objects that have none; strips it from cluster-scoped ones.</summary>
    public static Manifest Normalize(Manifest manifest, ResourceRef resource, string appNamespace)
    {
        var body = (JsonObject)manifest.Body.DeepClone();
        var metadata = (JsonObject)body[Manifest.MetadataField]!;
        string? ns;
        if (resource.Namespaced)
        {
            ns = string.IsNullOrEmpty(manifest.Namespace) ? appNamespace : manifest.Namespace;
            metadata[Manifest.NamespaceField] = ns;
        }
        else
        {
            ns = null;
            metadata.Remove(Manifest.NamespaceField);
        }
        return manifest with { Namespace = ns, Body = body };
    }

    private async Task<IReadOnlyDictionary<string, ResourceRef>?> LoadAsync(string apiVersion, CancellationToken ct)
    {
        var slash = apiVersion.IndexOf(GroupSeparator, StringComparison.Ordinal);
        var (group, version, path) = slash < 0
            ? ("", apiVersion, CorePath + apiVersion)
            : (apiVersion[..slash], apiVersion[(slash + 1)..], GroupPath + apiVersion);

        var json = await _rest.GetAsync(path, ct).ConfigureAwait(false);
        if (json is null)
            return null;

        var result = new Dictionary<string, ResourceRef>(StringComparer.Ordinal);
        foreach (var item in json["resources"]?.AsArray() ?? [])
        {
            var name = (string?)item?["name"];
            var kind = (string?)item?["kind"];
            if (name is null || kind is null || name.Contains(SubresourceSeparator, StringComparison.Ordinal))
                continue;
            result.TryAdd(kind, new ResourceRef(group, version, name, (bool?)item!["namespaced"] ?? false));
        }
        return result;
    }
}

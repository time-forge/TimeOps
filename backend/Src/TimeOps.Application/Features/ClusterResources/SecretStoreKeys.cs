using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Secrets;

namespace TimeOps.Application.Features.ClusterResources;

/// <summary>
/// Which keys of a cluster Secret a TimeOps application fills from workspace secrets: the next apply writes those values
/// again ("store values win"), so a hand edit there is temporary. Known for the managed Secret and for a Secret's
/// <c>stringData</c> in a YAML source; a chart's Secrets are not mapped (the generic managed warning applies).
/// </summary>
public static class SecretStoreKeys
{
    private const string SecretKind = "Secret";
    private const string CoreApiVersion = "v1";
    private const string StringDataField = "stringData";

    /// <param name="yaml">The application's YAML source (decrypted), null for Helm sources.</param>
    public static IReadOnlyList<SecretStoreKey> Find(App app, string? yaml, string ns, string name)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (app.ManagedSecretName == name && app.Namespace == ns)
            foreach (var key in app.ManagedSecretKeys())
                result[key] = key;

        if (app.SourceType == AppSourceType.Yaml && !string.IsNullOrWhiteSpace(yaml))
        {
            IReadOnlyList<Manifest> manifests;
            try
            {
                manifests = ManifestParser.Parse(yaml);
            }
            catch (ManifestFormatException)
            {
                manifests = [];
            }
            foreach (var manifest in manifests.Where(m => m.Kind == SecretKind && m.ApiVersion == CoreApiVersion && m.Name == name
                                                           && (m.Namespace ?? app.Namespace) == ns))
            {
                if (manifest.Body[StringDataField] is not System.Text.Json.Nodes.JsonObject stringData) continue;
                foreach (var (key, value) in stringData)
                {
                    // One key at a time, so each reference is tied to its key.
                    var single = (System.Text.Json.Nodes.JsonObject)manifest.Body.DeepClone();
                    single[StringDataField] = new System.Text.Json.Nodes.JsonObject { [key] = value?.DeepClone() };
                    var names = SecretPlaceholders.ScanManifests([manifest with { Body = single }]).Names;
                    if (names.Count > 0) result[key] = string.Join(", ", names);
                }
            }
        }
        return [.. result.Select(r => new SecretStoreKey(r.Key, r.Value))];
    }
}

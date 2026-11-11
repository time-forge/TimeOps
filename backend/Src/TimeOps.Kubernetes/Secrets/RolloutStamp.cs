using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>
/// Helm's checksum-annotation practice, applied by TimeOps: workloads whose pod spec reads a rendered Secret holding
/// secret-store values get <see cref="ChecksumAnnotation"/> on their pod template. A changed value changes the checksum,
/// so Kubernetes rolls the pods; unchanged values leave the template unchanged. Only the hash is written, never a value.
/// Deployments, StatefulSets, DaemonSets and CronJobs are stamped; Jobs are not (their pod template is immutable).
/// </summary>
public static class RolloutStamp
{
    public const string ChecksumAnnotation = "timeops.io/secrets-checksum";
    private const string AppsGroup = "apps";
    private const string BatchGroup = "batch";
    private static readonly HashSet<string> AppsWorkloads = new(StringComparer.Ordinal) { "Deployment", "StatefulSet", "DaemonSet" };
    private const string CronJobKind = "CronJob";
    private const string DataField = "data";
    private const string StringDataField = "stringData";
    private const string ContainersField = "containers";
    private const string InitContainersField = "initContainers";

    /// <param name="defaultNamespace">
    /// The application's namespace: objects without <c>metadata.namespace</c> are applied there, so a Secret and a workload
    /// match whether the render writes the namespace on both, one or neither.
    /// </param>
    public static IReadOnlyList<Manifest> Apply(IReadOnlyList<Manifest> manifests, IReadOnlyCollection<string> storeValues, string defaultNamespace)
    {
        var secrets = StoreSecrets(manifests, storeValues, defaultNamespace);
        if (secrets.Count == 0) return manifests;
        return manifests.Select(m => Stamp(m, secrets, defaultNamespace)).ToList();
    }

    /// <summary>
    /// Rendered Secrets (by namespace and name) with their keys that hold a store value: key → value. Other keys (e.g. a
    /// password the chart generates on every render) are left out, so they never change the checksum.
    /// </summary>
    private static Dictionary<(string, string), Dictionary<string, string>> StoreSecrets(IReadOnlyList<Manifest> manifests,
        IReadOnlyCollection<string> storeValues, string defaultNamespace)
    {
        var result = new Dictionary<(string, string), Dictionary<string, string>>();
        foreach (var m in manifests.Where(m => m.Kind == KnownKinds.Secret && m.Group == KnownKinds.CoreGroup))
        {
            var data = new Dictionary<string, string>(StringComparer.Ordinal);
            if (m.Body[DataField] is JsonObject encoded)
                foreach (var (key, value) in encoded)
                    if (SecretPreserver.Decode(value) is { } text) data[key] = text;
            if (m.Body[StringDataField] is JsonObject plain)
                foreach (var (key, value) in plain)
                    if (value is JsonValue v && v.TryGetValue<string>(out var text)) data[key] = text;
            var held = data.Where(p => ValueMask.Holds(p.Value, storeValues)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (held.Count > 0) result[(m.Namespace ?? defaultNamespace, m.Name)] = held;
        }
        return result;
    }

    private static Manifest Stamp(Manifest manifest, Dictionary<(string, string), Dictionary<string, string>> secrets, string defaultNamespace)
    {
        string[]? templatePath = manifest switch
        {
            { Group: AppsGroup } when AppsWorkloads.Contains(manifest.Kind) => ["spec", "template"],
            { Group: BatchGroup, Kind: CronJobKind } => ["spec", "jobTemplate", "spec", "template"],
            _ => null,
        };
        if (templatePath is null || Navigate(manifest.Body, templatePath) is not JsonObject template || template["spec"] is not JsonObject pod)
            return manifest;

        var reads = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (secret, key) in References(pod))
        {
            if (!secrets.TryGetValue((manifest.Namespace ?? defaultNamespace, secret), out var data)) continue;
            foreach (var (k, v) in data.Where(p => key is null || p.Key == key))
                reads.Add($"{secret}\0{k}\0{v}");
        }
        if (reads.Count == 0) return manifest;

        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', reads))));
        var body = (JsonObject)manifest.Body.DeepClone();
        var copy = (JsonObject)Navigate(body, templatePath)!;
        var metadata = copy[Manifest.MetadataField] as JsonObject ?? (JsonObject)(copy[Manifest.MetadataField] = new JsonObject());
        var annotations = metadata[Manifest.AnnotationsField] as JsonObject ?? (JsonObject)(metadata[Manifest.AnnotationsField] = new JsonObject());
        annotations[ChecksumAnnotation] = checksum;
        return manifest with { Body = body };
    }

    /// <summary>Secrets the pod spec reads: (name, key) for <c>secretKeyRef</c>, (name, null) for whole-Secret references.</summary>
    private static IEnumerable<(string Secret, string? Key)> References(JsonObject pod)
    {
        foreach (var field in new[] { ContainersField, InitContainersField })
        {
            if (pod[field] is not JsonArray containers) continue;
            foreach (var container in containers.OfType<JsonObject>())
            {
                if (container["env"] is JsonArray env)
                    foreach (var e in env.OfType<JsonObject>())
                        if (e["valueFrom"]?["secretKeyRef"] is JsonObject r && Text(r["name"]) is { } name)
                            yield return (name, Text(r["key"]));
                if (container["envFrom"] is JsonArray envFrom)
                    foreach (var e in envFrom.OfType<JsonObject>())
                        if (Text(e["secretRef"]?["name"]) is { } name)
                            yield return (name, null);
            }
        }
        if (pod["volumes"] is not JsonArray volumes) yield break;
        foreach (var volume in volumes.OfType<JsonObject>())
        {
            if (Text(volume["secret"]?["secretName"]) is { } name) yield return (name, null);
            if (volume["projected"]?["sources"] is JsonArray sources)
                foreach (var source in sources.OfType<JsonObject>())
                    if (Text(source["secret"]?["name"]) is { } projected)
                        yield return (projected, null);
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    private static JsonNode? Navigate(JsonNode? node, IEnumerable<string> path)
    {
        foreach (var part in path) node = node?[part];
        return node;
    }
}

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
/// Workspace variables (<see cref="ApplyVariables"/>) do the same through <see cref="VariablesChecksumAnnotation"/>, for the
/// ConfigMaps and Secrets that hold one, from the variables' values alone: a variable is ordinary text, often next to
/// something the chart generates. Two annotations: the secrets one keeps the value earlier versions wrote.
/// Deployments, StatefulSets, DaemonSets and CronJobs are stamped; Jobs are not (their pod template is immutable).
/// </summary>
public static class RolloutStamp
{
    public const string ChecksumAnnotation = "timeops.io/secrets-checksum";
    public const string VariablesChecksumAnnotation = "timeops.io/variables-checksum";
    private const string ConfigMapKind = "ConfigMap";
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
        // The hashed text is part of the contract: another format would restart every workload on the next apply.
        return manifests.Select(m => Stamp(m, ChecksumAnnotation, defaultNamespace, (ns, reference) =>
            reference.Kind == KnownKinds.Secret && secrets.TryGetValue((ns, reference.Name), out var data)
                ? Read(data, reference.Key).Select(p => $"{reference.Name}\0{p.Key}\0{p.Value}")
                : [])).ToList();
    }

    /// <summary>
    /// Stamps the workloads reading a ConfigMap or Secret key that holds one of <paramref name="variableValues"/>: the ones
    /// TimeOps wrote itself (<see cref="Manifest.VariableKeys"/>) exactly, the ones that went through helm by their text.
    /// </summary>
    /// <param name="defaultNamespace">As for <see cref="Apply"/>.</param>
    public static IReadOnlyList<Manifest> ApplyVariables(IReadOnlyList<Manifest> manifests, IReadOnlyCollection<string> variableValues,
        string defaultNamespace)
    {
        if (variableValues.Count == 0) return manifests;
        var secrets = VariableKeys(manifests, KnownKinds.Secret, SecretData, variableValues, defaultNamespace);
        var configMaps = VariableKeys(manifests, ConfigMapKind, ConfigMapData, variableValues, defaultNamespace);
        if (secrets.Count + configMaps.Count == 0) return manifests;
        return manifests.Select(m => Stamp(m, VariablesChecksumAnnotation, defaultNamespace, (ns, reference) =>
            (reference.Kind == ConfigMapKind ? configMaps : secrets).TryGetValue((ns, reference.Name), out var data)
                ? Read(data, reference.Key).Select(p => $"{reference.Kind}\0{reference.Name}\0{p.Key}\0{p.Value}")
                : [])).ToList();
    }

    private static IEnumerable<KeyValuePair<string, string>> Read(Dictionary<string, string> data, string? key) =>
        data.Where(p => key is null || p.Key == key);

    /// <summary>Rendered objects of a kind (by namespace and name): key → the variable values it holds. Keys holding none are left out.</summary>
    private static Dictionary<(string, string), Dictionary<string, string>> VariableKeys(IReadOnlyList<Manifest> manifests, string kind,
        Func<Manifest, Dictionary<string, string>> read, IReadOnlyCollection<string> variableValues, string defaultNamespace)
    {
        var result = new Dictionary<(string, string), Dictionary<string, string>>();
        foreach (var m in manifests.Where(m => m.Kind == kind && m.Group == KnownKinds.CoreGroup))
        {
            var held = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, text) in read(m))
            {
                // A short value inside a Secret's text may be part of a generated password: not looked for there.
                var values = m.VariableKeys?.GetValueOrDefault(key)
                             ?? SecretPlaceholders.JoinValues(ValueText.Held(text, variableValues, shortInside: kind == ConfigMapKind));
                if (values.Length > 0) held[key] = values;
            }
            if (held.Count > 0) result[(m.Namespace ?? defaultNamespace, m.Name)] = held;
        }
        return result;
    }

    private static Dictionary<string, string> ConfigMapData(Manifest manifest) =>
        (manifest.Body[DataField] as JsonObject ?? []).Select(p => (p.Key, Value: Text(p.Value))).Where(p => p.Value is not null)
            .ToDictionary(p => p.Key, p => p.Value!, StringComparer.Ordinal);

    /// <summary>The decoded <c>data</c> and the <c>stringData</c> of a Secret.</summary>
    private static Dictionary<string, string> SecretData(Manifest manifest)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        if (manifest.Body[DataField] is JsonObject encoded)
            foreach (var (key, value) in encoded)
                if (SecretPreserver.Decode(value) is { } text) data[key] = text;
        if (manifest.Body[StringDataField] is JsonObject plain)
            foreach (var (key, value) in plain)
                if (value is JsonValue v && v.TryGetValue<string>(out var text)) data[key] = text;
        return data;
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
            var held = SecretData(m).Where(p => ValueMask.Holds(p.Value, storeValues)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            if (held.Count > 0) result[(m.Namespace ?? defaultNamespace, m.Name)] = held;
        }
        return result;
    }

    /// <param name="read">What a reference of a pod in a namespace reads, as text for the hash; empty = nothing that counts.</param>
    private static Manifest Stamp(Manifest manifest, string annotation, string defaultNamespace, Func<string, Reference, IEnumerable<string>> read)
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
        foreach (var reference in References(pod)) reads.UnionWith(read(manifest.Namespace ?? defaultNamespace, reference));
        if (reads.Count == 0) return manifest;

        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', reads))));
        var body = (JsonObject)manifest.Body.DeepClone();
        var copy = (JsonObject)Navigate(body, templatePath)!;
        var metadata = copy[Manifest.MetadataField] as JsonObject ?? (JsonObject)(copy[Manifest.MetadataField] = new JsonObject());
        var annotations = metadata[Manifest.AnnotationsField] as JsonObject ?? (JsonObject)(metadata[Manifest.AnnotationsField] = new JsonObject());
        annotations[annotation] = checksum;
        return manifest with { Body = body };
    }

    /// <summary>A Secret or ConfigMap a pod reads; <see cref="Key"/> null = all of it.</summary>
    private readonly record struct Reference(string Kind, string Name, string? Key);

    /// <summary>Secrets and ConfigMaps the pod spec reads: one key (<c>secretKeyRef</c>, <c>configMapKeyRef</c>) or the whole object.</summary>
    private static IEnumerable<Reference> References(JsonObject pod)
    {
        foreach (var field in new[] { ContainersField, InitContainersField })
        {
            if (pod[field] is not JsonArray containers) continue;
            foreach (var container in containers.OfType<JsonObject>())
            {
                if (container["env"] is JsonArray env)
                    foreach (var e in env.OfType<JsonObject>())
                    {
                        if (e["valueFrom"]?["secretKeyRef"] is JsonObject r && Text(r["name"]) is { } name)
                            yield return new Reference(KnownKinds.Secret, name, Text(r["key"]));
                        if (e["valueFrom"]?["configMapKeyRef"] is JsonObject c && Text(c["name"]) is { } configMap)
                            yield return new Reference(ConfigMapKind, configMap, Text(c["key"]));
                    }
                if (container["envFrom"] is JsonArray envFrom)
                    foreach (var e in envFrom.OfType<JsonObject>())
                    {
                        if (Text(e["secretRef"]?["name"]) is { } name) yield return new Reference(KnownKinds.Secret, name, null);
                        if (Text(e["configMapRef"]?["name"]) is { } configMap) yield return new Reference(ConfigMapKind, configMap, null);
                    }
            }
        }
        if (pod["volumes"] is not JsonArray volumes) yield break;
        foreach (var volume in volumes.OfType<JsonObject>())
        {
            if (Text(volume["secret"]?["secretName"]) is { } name) yield return new Reference(KnownKinds.Secret, name, null);
            if (Text(volume["configMap"]?["name"]) is { } configMap) yield return new Reference(ConfigMapKind, configMap, null);
            if (volume["projected"]?["sources"] is not JsonArray sources) continue;
            foreach (var source in sources.OfType<JsonObject>())
            {
                if (Text(source["secret"]?["name"]) is { } projected) yield return new Reference(KnownKinds.Secret, projected, null);
                if (Text(source["configMap"]?["name"]) is { } projectedMap) yield return new Reference(ConfigMapKind, projectedMap, null);
            }
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    private static JsonNode? Navigate(JsonNode? node, IEnumerable<string> path)
    {
        foreach (var part in path) node = node?[part];
        return node;
    }
}

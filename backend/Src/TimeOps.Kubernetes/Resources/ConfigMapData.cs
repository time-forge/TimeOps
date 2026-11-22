using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>One ConfigMap key: <see cref="Text"/> from <c>data</c>, or null for a <c>binaryData</c> key (size only).</summary>
public sealed record ConfigMapValue(string Name, string? Text, int Bytes)
{
    public bool Binary => Text is null;
}

/// <summary>
/// Reads and changes a ConfigMap's values for the detail sheet. Text keys live in <c>data</c>, binary ones in
/// <c>binaryData</c> (base64); a key is in one of them only.
/// </summary>
public static class ConfigMapData
{
    public const string BinaryDataField = "binaryData";
    /// <summary>Total size of a ConfigMap in the API server.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>Same key rule as Secrets (Kubernetes uses one rule for both).</summary>
    public static bool IsValidKey(string key) => SecretData.IsValidKey(key);

    /// <summary>Every key of <c>data</c> and <c>binaryData</c>, sorted by name.</summary>
    public static IReadOnlyList<ConfigMapValue> Read(JsonObject configMap)
    {
        var result = new Dictionary<string, ConfigMapValue>(StringComparer.Ordinal);
        if (configMap[ResourceSanitizer.DataField] is JsonObject data)
            foreach (var (key, node) in data)
            {
                var text = node is JsonValue value && value.TryGetValue<string>(out var s) ? s : node?.ToJsonString() ?? "";
                result[key] = new ConfigMapValue(key, text, Encoding.UTF8.GetByteCount(text));
            }
        if (configMap[BinaryDataField] is JsonObject binary)
            foreach (var (key, node) in binary)
                if (!result.ContainsKey(key))
                    result[key] = new ConfigMapValue(key, null, DecodedLength((string?)node));
        return [.. result.Values.OrderBy(v => v.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Merge patch that sets text values and removes keys, conditional on <paramref name="resourceVersion"/> (a
    /// concurrent change answers 409). A removed key is dropped from whichever map of <paramref name="live"/> holds it;
    /// a set key that was binary leaves <c>binaryData</c>.
    /// </summary>
    public static JsonObject Patch(JsonObject live, string resourceVersion, IReadOnlyDictionary<string, string> set,
        IReadOnlyCollection<string> remove)
    {
        var liveBinary = live[BinaryDataField] as JsonObject;
        var data = new JsonObject();
        var binary = new JsonObject();
        foreach (var (key, value) in set)
        {
            if (!IsValidKey(key)) throw new ArgumentException("A ConfigMap key is not valid.", nameof(set));
            data[key] = value;
            if (liveBinary?.ContainsKey(key) == true) binary[key] = null;
        }
        foreach (var key in remove)
        {
            if (set.ContainsKey(key)) continue;
            if (liveBinary?.ContainsKey(key) == true) binary[key] = null;
            else data[key] = null;
        }

        var patch = new JsonObject
        {
            [Manifest.MetadataField] = new JsonObject { [ResourceSanitizer.ResourceVersionField] = resourceVersion },
        };
        if (data.Count > 0) patch[ResourceSanitizer.DataField] = data;
        if (binary.Count > 0) patch[BinaryDataField] = binary;
        return patch;
    }

    private static int DecodedLength(string? base64)
    {
        try
        {
            return Convert.FromBase64String(base64 ?? "").Length;
        }
        catch (FormatException)
        {
            return 0;
        }
    }
}

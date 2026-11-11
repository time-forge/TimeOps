using System.Text;
using System.Text.Json.Nodes;

namespace TimeOps.Kubernetes.Apply;

/// <summary>
/// Charts that generate random values render new Secret data on every render. Existing data keys of a Secret keep the
/// cluster's value (new keys are added) unless <c>overwriteSecrets</c>, except keys holding a secret-store value: those
/// are always applied as rendered (a changed store value must land). <c>stringData</c> is folded into <c>data</c> first.
/// </summary>
public static class SecretPreserver
{
    public const string SecretKind = "Secret";
    private const string DataField = "data";
    private const string StringDataField = "stringData";

    /// <returns>The body to apply and the keys whose rendered value was replaced by the cluster's (names only).</returns>
    public static (JsonObject Body, IReadOnlyList<string> Kept) Prepare(JsonObject rendered, JsonObject? live, bool overwrite,
        IReadOnlyCollection<string>? storeValues = null)
    {
        var body = (JsonObject)rendered.DeepClone();
        var data = body[DataField] as JsonObject ?? [];
        if (body[StringDataField] is JsonObject stringData)
        {
            foreach (var (key, value) in stringData)
                data[key] = Convert.ToBase64String(Encoding.UTF8.GetBytes((string?)value ?? ""));
            body.Remove(StringDataField);
        }
        if (data.Count > 0 || body.ContainsKey(DataField)) body[DataField] = data;

        var kept = new List<string>();
        if (!overwrite && live?[DataField] is JsonObject liveData)
        {
            foreach (var key in data.Select(p => p.Key).ToList())
            {
                if (liveData[key] is { } liveValue && !JsonNode.DeepEquals(liveValue, data[key]) && !HoldsStoreValue(data[key], storeValues))
                {
                    data[key] = liveValue.DeepClone();
                    kept.Add(key);
                }
            }
        }
        return (body, kept);
    }

    private static bool HoldsStoreValue(JsonNode? encoded, IReadOnlyCollection<string>? storeValues) =>
        storeValues is { Count: > 0 } && Decode(encoded) is { } value && Secrets.ValueMask.Holds(value, storeValues);

    /// <summary>The UTF-8 text of a base64 data value, or null when it is not one.</summary>
    internal static string? Decode(JsonNode? encoded)
    {
        if (encoded is not JsonValue v || !v.TryGetValue<string>(out var text)) return null;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(text));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

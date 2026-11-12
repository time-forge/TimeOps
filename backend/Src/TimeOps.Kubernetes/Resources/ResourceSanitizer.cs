using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>A Secret key as the UI may see it: its name and decoded size, never its value.</summary>
public sealed record SecretKeyInfo(string Name, int Bytes);

/// <summary>An object ready to leave the engine; <see cref="SecretKeys"/> is set for Secrets only.</summary>
public sealed record SanitizedObject(JsonObject Body, IReadOnlyList<SecretKeyInfo>? SecretKeys);

/// <summary>
/// Strips what must never reach the Api's responses: <c>managedFields</c>, the
/// <c>kubectl.kubernetes.io/last-applied-configuration</c> annotation (a client-side <c>kubectl apply</c> copies the
/// whole object there, Secret data included) and, for Secrets, every value (<c>data</c> / <c>stringData</c>; Helm
/// release Secrets included). Secret data keys stay, each value replaced by <see cref="HiddenValue"/>.
/// </summary>
public static class ResourceSanitizer
{
    public const string LastAppliedAnnotation = "kubectl.kubernetes.io/last-applied-configuration";
    public const string ManagedFieldsField = "managedFields";
    public const string StatusField = "status";
    public const string DataField = "data";
    public const string StringDataField = "stringData";
    public const string ResourceVersionField = "resourceVersion";
    private const char Padding = '=';

    /// <summary>The text shown instead of a Secret value.</summary>
    public static string HiddenValue(int bytes) => $"(hidden, {bytes} bytes)";

    /// <param name="kind">
    /// The catalog kind the object was read as. Items of a LIST response carry no <c>kind</c>, so it is never sniffed
    /// from the object: a Secret is always recognised.
    /// </param>
    /// <param name="revealSecretData">
    /// Keep a Secret's <c>data</c> as stored (base64), for the YAML editor only (an audited reveal). <c>stringData</c>,
    /// managed fields and last-applied are still removed.
    /// </param>
    public static SanitizedObject Sanitize(ResourceKind kind, JsonObject obj, bool revealSecretData = false) =>
        Sanitize(obj, kind == ResourceKinds.Secret, revealSecretData);

    /// <summary>
    /// <see cref="Sanitize(ResourceKind, JsonObject, bool)"/> for an object of any kind (an application's tree): a core
    /// Secret is recognised by the <paramref name="apiVersion"/> and <paramref name="kind"/> it was read as.
    /// </summary>
    public static SanitizedObject Sanitize(string apiVersion, string kind, JsonObject obj) =>
        Sanitize(obj, apiVersion == KnownKinds.CoreVersion && kind == KnownKinds.Secret, revealSecretData: false);

    private static SanitizedObject Sanitize(JsonObject obj, bool secret, bool revealSecretData)
    {
        var body = (JsonObject)obj.DeepClone();
        if (body[Manifest.MetadataField] is JsonObject metadata)
        {
            metadata.Remove(ManagedFieldsField);
            if (metadata[Manifest.AnnotationsField] is JsonObject annotations)
            {
                annotations.Remove(LastAppliedAnnotation);
                if (annotations.Count == 0) metadata.Remove(Manifest.AnnotationsField);
            }
        }
        if (!secret) return new SanitizedObject(body, null);
        if (revealSecretData)
        {
            body.Remove(StringDataField);
            return new SanitizedObject(body, null);
        }

        var keys = new List<SecretKeyInfo>();
        var hidden = new JsonObject();
        if (body[DataField] is JsonObject data)
            foreach (var (key, value) in data)
            {
                var bytes = DecodedLength(value is JsonValue v && v.TryGetValue<string>(out var text) ? text : "");
                keys.Add(new SecretKeyInfo(key, bytes));
                hidden[key] = HiddenValue(bytes);
            }
        if (body[StringDataField] is JsonObject stringData)
            foreach (var (key, value) in stringData)
                if (!hidden.ContainsKey(key))
                {
                    var bytes = System.Text.Encoding.UTF8.GetByteCount(value is JsonValue v && v.TryGetValue<string>(out var text) ? text : "");
                    keys.Add(new SecretKeyInfo(key, bytes));
                    hidden[key] = HiddenValue(bytes);
                }
        body.Remove(StringDataField);
        body.Remove(DataField);
        if (hidden.Count > 0) body[DataField] = hidden;
        keys.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new SanitizedObject(body, keys);
    }

    /// <summary>The object for the YAML editor: sanitized, without <c>status</c> (the server owns it).</summary>
    public static JsonObject ForEditor(ResourceKind kind, JsonObject obj, bool revealSecretData = false)
    {
        var body = Sanitize(kind, obj, revealSecretData).Body;
        body.Remove(StatusField);
        return body;
    }

    /// <summary>Bytes of a base64 value without decoding it.</summary>
    private static int DecodedLength(string base64)
    {
        var length = base64.Length;
        if (length == 0) return 0;
        var padding = base64[^1] == Padding ? base64.Length > 1 && base64[^2] == Padding ? 2 : 1 : 0;
        return length / 4 * 3 - padding + (length % 4 == 0 ? 0 : length % 4 - 1);
    }
}

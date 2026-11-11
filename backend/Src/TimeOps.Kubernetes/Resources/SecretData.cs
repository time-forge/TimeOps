using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TimeOps.Kubernetes.Manifests;

namespace TimeOps.Kubernetes.Resources;

/// <summary>One Secret key with its value decoded; <see cref="Text"/> is null for a value that is not UTF-8 text.</summary>
public sealed record SecretValue(string Name, string? Text, int Bytes)
{
    public bool Binary => Text is null;
}

/// <summary>A Secret key name or value cannot be used; the message names the key, never a value.</summary>
public sealed class SecretDataException(string message) : Exception(message);

/// <summary>
/// Reads and changes a Secret's values (decoded / encoded here; base64 never reaches the UI's form). The values are
/// secrets: callers never log or store them.
/// </summary>
public static partial class SecretData
{
    /// <summary>Kubernetes key-name limit.</summary>
    public const int KeyMaxLength = 253;
    /// <summary>Total size of a Secret in the API server.</summary>
    public const int MaxBytes = 1024 * 1024;
    private const int ShownKeyLength = 60;
    private const string Ellipsis = "…";

    /// <summary>Strict UTF-8: a value with invalid bytes is binary (shown by size only, not editable as text).</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [GeneratedRegex("^[-._a-zA-Z0-9]+$")]
    private static partial Regex KeyRegex();

    public static bool IsValidKey(string key) => key.Length is > 0 and <= KeyMaxLength && KeyRegex().IsMatch(key);

    /// <summary>Every key of <c>data</c> (and <c>stringData</c>, rarely stored) decoded, sorted by name.</summary>
    public static IReadOnlyList<SecretValue> Decode(JsonObject secret)
    {
        var result = new Dictionary<string, SecretValue>(StringComparer.Ordinal);
        if (secret[ResourceSanitizer.DataField] is JsonObject data)
            foreach (var (key, node) in data)
            {
                byte[] bytes;
                try
                {
                    bytes = Convert.FromBase64String((string?)node ?? "");
                }
                catch (FormatException)
                {
                    bytes = [];
                }
                result[key] = new SecretValue(key, TryText(bytes), bytes.Length);
            }
        if (secret[ResourceSanitizer.StringDataField] is JsonObject stringData)
            foreach (var (key, node) in stringData)
                if (!result.ContainsKey(key))
                {
                    var text = (string?)node ?? "";
                    result[key] = new SecretValue(key, text, Encoding.UTF8.GetByteCount(text));
                }
        return [.. result.Values.OrderBy(v => v.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Merge patch that sets (UTF-8 text → base64) and removes keys, conditional on <paramref name="resourceVersion"/>
    /// (a concurrent change answers 409).
    /// </summary>
    /// <exception cref="SecretDataException">Invalid key name.</exception>
    public static JsonObject Patch(string resourceVersion, IReadOnlyDictionary<string, string> set, IReadOnlyCollection<string> remove)
    {
        var data = new JsonObject();
        foreach (var (key, value) in set)
        {
            if (!IsValidKey(key)) throw new SecretDataException($"'{Shorten(key)}' is not a valid key: letters, digits, '-', '_' and '.' only.");
            data[key] = Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        }
        foreach (var key in remove)
            if (!set.ContainsKey(key)) data[key] = null;
        return new JsonObject
        {
            [Manifest.MetadataField] = new JsonObject { [ResourceSanitizer.ResourceVersionField] = resourceVersion },
            [ResourceSanitizer.DataField] = data,
        };
    }

    private static string? TryText(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string Shorten(string key) => key.Length > ShownKeyLength ? key[..ShownKeyLength] + Ellipsis : key;
}

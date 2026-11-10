using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// Helm values from a profile's YAML mapping to JSON, with YAML's types: a quoted scalar is a string (<c>"1.10"</c>); a
/// plain one is a boolean, integer or float when it reads as one (YAML 1.2 core schema), else a string. <c>$TIMEOPS_*</c>
/// references are expanded first, so <c>replicas: $TIMEOPS_INPUT_REPLICAS</c> becomes a number.
/// </summary>
public static partial class HelmValues
{
    [GeneratedRegex("^[-+]?[0-9]+$")]
    private static partial Regex IntegerRegex();

    [GeneratedRegex("^[-+]?(\\.[0-9]+|[0-9]+(\\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex FloatRegex();

    private static readonly HashSet<string> Trues = new(StringComparer.Ordinal) { "true", "True", "TRUE" };
    private static readonly HashSet<string> Falses = new(StringComparer.Ordinal) { "false", "False", "FALSE" };

    /// <summary>An object (empty when there are no values).</summary>
    public static JsonNode ToJson(object? values, Func<string, string> expand) => Convert(values, expand) ?? new JsonObject();

    private static JsonNode? Convert(object? node, Func<string, string> expand) => node switch
    {
        null => null,
        ModuleScalar { Quoted: true } scalar => JsonValue.Create(expand(scalar.Value)),
        ModuleScalar scalar => Plain(expand(scalar.Value)),
        string text => Plain(expand(text)),
        bool flag => JsonValue.Create(flag),
        IDictionary map => Object(map, expand),
        IEnumerable list => new JsonArray(list.Cast<object?>().Select(i => Convert(i, expand)).ToArray()),
        _ => Plain(System.Convert.ToString(node, CultureInfo.InvariantCulture) ?? ""),
    };

    private static JsonObject Object(IDictionary map, Func<string, string> expand)
    {
        // Enumerate through the key collection: YamlDotNet's dictionaries yield KeyValuePair, not DictionaryEntry.
        var result = new JsonObject();
        foreach (var key in map.Keys)
            result[System.Convert.ToString(key, CultureInfo.InvariantCulture) ?? ""] = Convert(map[key], expand);
        return result;
    }

    private static JsonNode? Plain(string text)
    {
        if (Trues.Contains(text)) return JsonValue.Create(true);
        if (Falses.Contains(text)) return JsonValue.Create(false);
        if (IntegerRegex().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
            return JsonValue.Create(integer);
        if (FloatRegex().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return JsonValue.Create(number);
        return JsonValue.Create(text);
    }
}

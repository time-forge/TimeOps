using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>
/// Multi-document YAML (a <c>helm template</c> output or plain manifests) to <see cref="Manifest"/>s. Empty and
/// comment-only documents are skipped. Scalars keep YAML 1.2 core types: a quoted scalar is a string (<c>"1.10"</c>), a
/// plain one is a boolean, integer, float or null when it reads as one.
/// </summary>
public static partial class ManifestParser
{
    private const string HookAnnotation = "helm.sh/hook";
    private const char ByteOrderMark = '\uFEFF';

    [GeneratedRegex("^[-+]?[0-9]+$")]
    private static partial Regex IntegerRegex();

    [GeneratedRegex("^[-+]?(\\.[0-9]+|[0-9]+(\\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex FloatRegex();

    private static readonly HashSet<string> Nulls = new(StringComparer.Ordinal) { "", "~", "null", "Null", "NULL" };
    private static readonly HashSet<string> Trues = new(StringComparer.Ordinal) { "true", "True", "TRUE" };
    private static readonly HashSet<string> Falses = new(StringComparer.Ordinal) { "false", "False", "FALSE" };

    public static IReadOnlyList<Manifest> Parse(string yaml)
    {
        var stream = new YamlStream();
        try
        {
            // A byte order mark (files saved by some editors) is not content: YamlDotNet would make it part of the first key.
            stream.Load(new StringReader(yaml.StartsWith(ByteOrderMark) ? yaml[1..] : yaml));
        }
        catch (YamlException error)
        {
            throw new ManifestFormatException($"invalid YAML at line {error.Start.Line}: {error.Message}", error);
        }

        var result = new List<Manifest>();
        for (var i = 0; i < stream.Documents.Count; i++)
        {
            var root = stream.Documents[i].RootNode;
            if (root is YamlScalarNode { Value: null or "" }) continue;
            if (root is not YamlMappingNode mapping) throw new ManifestFormatException($"document {i + 1} is not a mapping");
            if (mapping.Children.Count == 0) continue;
            result.Add(ToManifest((JsonObject)ToJson(mapping)!, i + 1));
        }
        return result;
    }

    /// <summary>A plain (unquoted) scalar with this text would not read back as a string (null, boolean or number).</summary>
    internal static bool ReadsAsNonString(string text) =>
        Nulls.Contains(text) || Trues.Contains(text) || Falses.Contains(text) || IntegerRegex().IsMatch(text) || FloatRegex().IsMatch(text);

    private static Manifest ToManifest(JsonObject body, int index)
    {
        var apiVersion = (string?)body["apiVersion"];
        var kind = (string?)body["kind"];
        var metadata = body[Manifest.MetadataField] as JsonObject;
        var name = (string?)metadata?[Manifest.NameField];
        if (string.IsNullOrWhiteSpace(apiVersion)) throw new ManifestFormatException($"document {index} has no apiVersion");
        if (string.IsNullOrWhiteSpace(kind)) throw new ManifestFormatException($"document {index} has no kind");
        if (string.IsNullOrWhiteSpace(name)) throw new ManifestFormatException($"document {index} ({kind}) has no metadata.name");
        var ns = (string?)metadata?[Manifest.NamespaceField];
        var hook = (string?)metadata?[Manifest.AnnotationsField]?[HookAnnotation];
        return new Manifest(apiVersion, kind, name, string.IsNullOrWhiteSpace(ns) ? null : ns, body, HelmHooks.Phase(hook));
    }

    private static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(c =>
            KeyValuePair.Create(((YamlScalarNode)c.Key).Value ?? "", ToJson(c.Value)))),
        YamlSequenceNode list => new JsonArray(list.Children.Select(ToJson).ToArray()),
        YamlScalarNode scalar => Scalar(scalar),
        _ => null,
    };

    private static JsonNode? Scalar(YamlScalarNode scalar)
    {
        var text = scalar.Value ?? "";
        if (scalar.Style is not ScalarStyle.Plain and not ScalarStyle.Any) return JsonValue.Create(text);
        if (Nulls.Contains(text)) return null;
        if (Trues.Contains(text)) return JsonValue.Create(true);
        if (Falses.Contains(text)) return JsonValue.Create(false);
        if (IntegerRegex().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
            return JsonValue.Create(integer);
        if (FloatRegex().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return JsonValue.Create(number);
        return JsonValue.Create(text);
    }
}

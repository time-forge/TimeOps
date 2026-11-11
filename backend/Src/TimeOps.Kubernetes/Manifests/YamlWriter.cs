using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>
/// One object as a YAML document (for the YAML editor). Round-trips through <see cref="ManifestParser"/>: strings
/// that would read as another type (<c>"true"</c>, <c>"1.10"</c>, <c>""</c>, YAML 1.1 booleans such as <c>yes</c>)
/// are double-quoted, multi-line strings use the literal block style, key order is kept.
/// </summary>
public static class YamlWriter
{
    private const string NullText = "null";
    private const string TrueText = "true";
    private const string FalseText = "false";
    private const char NewLine = '\n';

    /// <summary>YAML 1.1 booleans other tools (kubectl's go-yaml v2) still read as booleans: always quoted.</summary>
    private static readonly HashSet<string> Yaml11Booleans = new(StringComparer.OrdinalIgnoreCase) { "y", "n", "yes", "no", "on", "off" };

    public static string Write(JsonObject obj)
    {
        using var writer = new StringWriter();
        var emitter = new Emitter(writer, new EmitterSettings(bestIndent: 2, bestWidth: int.MaxValue, isCanonical: false,
            maxSimpleKeyLength: 1024, skipAnchorName: true, indentSequences: false));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        Node(emitter, obj);
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return writer.ToString();
    }

    private static void Node(IEmitter emitter, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject map:
                emitter.Emit(new MappingStart(null, null, isImplicit: true, MappingStyle.Block));
                foreach (var (key, value) in map)
                {
                    String(emitter, key);
                    Node(emitter, value);
                }
                emitter.Emit(new MappingEnd());
                break;
            case JsonArray list:
                emitter.Emit(new SequenceStart(null, null, isImplicit: true, list.Count == 0 ? SequenceStyle.Flow : SequenceStyle.Block));
                foreach (var item in list) Node(emitter, item);
                emitter.Emit(new SequenceEnd());
                break;
            case null:
                Plain(emitter, NullText);
                break;
            case JsonValue value:
                switch (value.GetValueKind())
                {
                    case JsonValueKind.String:
                        String(emitter, value.GetValue<string>());
                        break;
                    case JsonValueKind.True:
                        Plain(emitter, TrueText);
                        break;
                    case JsonValueKind.False:
                        Plain(emitter, FalseText);
                        break;
                    case JsonValueKind.Number:
                        Plain(emitter, value.ToJsonString());
                        break;
                    default:
                        Plain(emitter, NullText);
                        break;
                }
                break;
        }
    }

    private static void String(IEmitter emitter, string text)
    {
        var style = text.Contains(NewLine) ? ScalarStyle.Literal
            : ManifestParser.ReadsAsNonString(text) || Yaml11Booleans.Contains(text) ? ScalarStyle.DoubleQuoted
            : ScalarStyle.Any;
        // isPlainImplicit false for quoted styles: the emitter must not fall back to a plain scalar.
        emitter.Emit(new Scalar(null, null, text, style, isPlainImplicit: style == ScalarStyle.Any, isQuotedImplicit: true));
    }

    private static void Plain(IEmitter emitter, string text) =>
        emitter.Emit(new Scalar(null, null, text, ScalarStyle.Plain, isPlainImplicit: true, isQuotedImplicit: false));
}

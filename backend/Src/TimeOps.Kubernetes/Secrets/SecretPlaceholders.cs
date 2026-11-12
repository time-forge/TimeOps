using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>A refused secret reference: where it is and why (never a value).</summary>
public sealed record PlaceholderIssue(string Path, string Message);

/// <summary>A reference that cannot be resolved at render time (validated sources never throw it).</summary>
public sealed class SecretPlaceholderException(string message) : Exception(message);

/// <summary>
/// <c>${{ secrets.NAME }}</c> references in Helm values and YAML manifests. They are found and replaced on parsed YAML
/// string scalars, never on raw text, so a value with quotes, newlines or <c>: </c> cannot change the document's
/// structure; a replaced scalar is always a string. <c>$${{</c> is a literal <c>${{</c>. Helm values accept references in
/// any string value (not keys); manifests only in <c>stringData</c> values of a core <c>kind: Secret</c>. Rendered
/// manifests (a chart's own values and templates, after helm) also accept them in the base64 <c>data</c> values of a
/// Secret (<c>b64enc</c>): <see cref="ScanRendered"/> finds them, <see cref="SubstituteManifests"/> replaces them.
/// </summary>
public static class SecretPlaceholders
{
    public const string Open = "${{";
    public const string Escape = "$${{";
    public const string Close = "}}";
    public const string Prefix = "secrets.";
    private const string SecretKind = "Secret";
    private const string StringDataField = "stringData";
    private const string DataField = "data";
    private const string LegacyPrefix = "secret.";
    private const string KeyMessage = "A secret reference cannot be a key; put it in a value.";
    private const string PlacementMessage =
        "Secret references are allowed only in stringData of a kind: Secret object. Put the value there and read it with secretKeyRef or envFrom.";
    private const string UnclosedMessage = "Unclosed secret reference: it needs a closing }}.";

    /// <summary>One piece of a scalar: literal text, a valid reference, or a malformed one (<see cref="Raw"/> = as written).</summary>
    private readonly record struct Token(string? Text, string? Name, string? Error, string? Raw = null);

    /// <summary>The canonical spelling for a malformed reference's content, e.g. <c>secret.db-password</c> → <c>${{ secrets.DB_PASSWORD }}</c>.</summary>
    public static string? Canonical(string inner)
    {
        var name = inner.Trim();
        if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) name = name[Prefix.Length..];
        else if (name.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase)) name = name[LegacyPrefix.Length..];
        return SecretNames.Normalize(name) is { } canonical ? Reference(canonical) : null;
    }

    /// <summary>The reference to write for <paramref name="name"/>: <c>${{ secrets.NAME }}</c>.</summary>
    public static string Reference(string name) => $"{Open} {Prefix}{name} {Close}";

    public static (IReadOnlySet<string> Names, IReadOnlyList<PlaceholderIssue> Issues) ScanValues(string valuesYaml)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var issues = new List<PlaceholderIssue>();
        if (!valuesYaml.Contains(Open, StringComparison.Ordinal)) return (names, issues);
        YamlStream stream;
        try
        {
            stream = Load(valuesYaml);
        }
        catch (YamlException)
        {
            return (names, issues); // the values validator reports the YAML error
        }
        foreach (var document in stream.Documents)
            Walk(document.RootNode, "", names, issues, rewrite: null);
        return (names, issues);
    }

    public static (IReadOnlySet<string> Names, IReadOnlyList<PlaceholderIssue> Issues) ScanManifests(IReadOnlyList<Manifest> manifests)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var issues = new List<PlaceholderIssue>();
        foreach (var manifest in manifests)
            WalkJson(manifest, manifest.Body, [], names, issues, values: null, rendered: false);
        return (names, issues);
    }

    /// <summary>
    /// Run time, on rendered manifests (any source): the names referenced in a Secret's <c>stringData</c> or (base64
    /// decoded) <c>data</c> values, and every valid reference anywhere else (<c>Misplaced</c>: the run refuses it rather
    /// than deploy the literal text). Malformed references (<c>${{ github.sha }}</c>) are neither: they stay as written.
    /// </summary>
    public static (IReadOnlySet<string> Names, IReadOnlyList<PlaceholderIssue> Misplaced) ScanRendered(IReadOnlyList<Manifest> manifests)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var misplaced = new List<PlaceholderIssue>();
        foreach (var manifest in manifests.Where(MayHoldReference))
            WalkJson(manifest, manifest.Body, [], names, misplaced, values: null, rendered: true);
        return (names, misplaced);
    }

    /// <summary>
    /// The values YAML with every reference replaced (input returned as is when it holds none). Run time is lenient: what
    /// <see cref="ScanValues"/> reports (a malformed <c>${{ … }}</c>, a reference in a key) stays as written, so a source
    /// saved before secrets existed (e.g. a CI config with <c>${{ github.sha }}</c>) still deploys.
    /// </summary>
    /// <remarks>
    /// <paramref name="keepEscaped"/> (values handed to helm): every <c>${{</c> in the result, whether from an escape, a
    /// malformed reference or a secret's value, is written as <c>$${{</c>, so the pass over the rendered manifests
    /// (<see cref="SubstituteManifests"/>) only resolves references the chart itself wrote and turns these back into
    /// <c>${{</c>. A value a template transforms (<c>sha256sum</c>) keeps the escape; <c>b64enc</c> in a Secret does not.
    /// </remarks>
    public static string SubstituteValues(string valuesYaml, IReadOnlyDictionary<string, string> values, bool keepEscaped = false)
    {
        if (!valuesYaml.Contains(Open, StringComparison.Ordinal)) return valuesYaml;
        var stream = Load(valuesYaml);
        foreach (var document in stream.Documents)
            Walk(document.RootNode, "", null, null, values, keepEscaped);
        using var writer = new StringWriter();
        stream.Save(writer, assignAnchors: false);
        return writer.ToString();
    }

    /// <summary>
    /// Copies of the rendered manifests with references in a Secret's <c>stringData</c> and (base64, re-encoded) <c>data</c>
    /// values replaced, and escapes unescaped. Lenient like <see cref="SubstituteValues"/>: a reference anywhere else stays
    /// as written (never substituted, so no value leaks; the run refuses those first, <see cref="ScanRendered"/>).
    /// </summary>
    public static IReadOnlyList<Manifest> SubstituteManifests(IReadOnlyList<Manifest> manifests, IReadOnlyDictionary<string, string> values) =>
        manifests.Select(m =>
        {
            if (!MayHoldReference(m)) return m;
            var body = (JsonObject)m.Body.DeepClone();
            WalkJson(m, body, [], null, null, values, rendered: true);
            return m with { Body = body };
        }).ToList();

    /// <summary>Text holding <c>${{</c>, or a core Secret (its <c>data</c> is base64: the text cannot show it).</summary>
    private static bool MayHoldReference(Manifest manifest) =>
        IsCoreSecret(manifest) || manifest.Body.ToJsonString().Contains(Open, StringComparison.Ordinal);

    private static bool IsCoreSecret(Manifest manifest) => manifest.Kind == SecretKind && manifest.Group.Length == 0;

    private static YamlStream Load(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return stream;
    }

    /// <summary>Scans (names/issues set) or rewrites (values set) a YAML node tree.</summary>
    private static void Walk(YamlNode node, string path, ISet<string>? names, List<PlaceholderIssue>? issues,
        IReadOnlyDictionary<string, string>? rewrite, bool keepEscaped = false)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var (key, value) in mapping.Children)
                {
                    var keyText = (key as YamlScalarNode)?.Value ?? "";
                    var childPath = path.Length == 0 ? keyText : $"{path}.{keyText}";
                    if (rewrite is null && Tokenize(keyText).Any(t => t.Name is not null || t.Error is not null))
                        issues!.Add(new PlaceholderIssue(childPath, KeyMessage));
                    Walk(value, childPath, names, issues, rewrite, keepEscaped);
                }
                break;
            case YamlSequenceNode sequence:
                for (var i = 0; i < sequence.Children.Count; i++)
                    Walk(sequence.Children[i], $"{path}[{i}]", names, issues, rewrite, keepEscaped);
                break;
            case YamlScalarNode scalar when scalar.Value is { } text && text.Contains(Open, StringComparison.Ordinal):
                if (rewrite is null)
                {
                    Collect(Tokenize(text), path, names!, issues!);
                }
                else
                {
                    scalar.Value = Render(Tokenize(text), rewrite, keepEscaped);
                    scalar.Style = ScalarStyle.DoubleQuoted; // always a string, whatever the value looks like
                }
                break;
        }
    }

    /// <summary>
    /// Validates (save: names + issues), scans (<paramref name="rendered"/>: names + misplaced references) or rewrites
    /// (<paramref name="values"/> set) a manifest body.
    /// </summary>
    private static void WalkJson(Manifest manifest, JsonNode? node, List<string> path, ISet<string>? names, List<PlaceholderIssue>? issues,
        IReadOnlyDictionary<string, string>? values, bool rendered)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj.ToList())
                {
                    path.Add(key);
                    if (values is null && Tokenize(key).Any(t => t.Name is not null || (!rendered && t.Error is not null)))
                        issues!.Add(new PlaceholderIssue(JsonPath(manifest, path), rendered ? PlacementMessage : KeyMessage));
                    if (child is JsonValue leaf && leaf.TryGetValue<string>(out var text))
                    {
                        if (Visit(manifest, path, text, names, issues, values, rendered) is { } replaced) obj[key] = replaced;
                    }
                    else
                    {
                        WalkJson(manifest, child, path, names, issues, values, rendered);
                    }
                    path.RemoveAt(path.Count - 1);
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    path.Add($"[{i}]");
                    if (array[i] is JsonValue leaf && leaf.TryGetValue<string>(out var text))
                    {
                        if (Visit(manifest, path, text, names, issues, values, rendered) is { } replaced) array[i] = replaced;
                    }
                    else
                    {
                        WalkJson(manifest, array[i], path, names, issues, values, rendered);
                    }
                    path.RemoveAt(path.Count - 1);
                }
                break;
        }
    }

    /// <summary>Scans one string (returns null) or returns its replacement (null when unchanged).</summary>
    private static string? Visit(Manifest manifest, List<string> path, string text, ISet<string>? names, List<PlaceholderIssue>? issues,
        IReadOnlyDictionary<string, string>? values, bool rendered)
    {
        var secretValue = IsCoreSecret(manifest) && path.Count == 2;
        // Rendered Secret data is base64 (a chart's b64enc): references are looked for in the decoded text.
        var encoded = rendered && secretValue && path[0] == DataField;
        if (encoded && !TryDecode(text, out text)) return null;
        if (!text.Contains(Open, StringComparison.Ordinal)) return null;
        var tokens = Tokenize(text);
        var allowed = secretValue && (path[0] == StringDataField || encoded);
        if (values is null)
        {
            if (rendered)
            {
                if (allowed) names!.UnionWith(tokens.Where(t => t.Name is not null).Select(t => t.Name!));
                else if (tokens.Any(t => t.Name is not null)) issues!.Add(new PlaceholderIssue(JsonPath(manifest, path), PlacementMessage));
                return null;
            }
            if (!tokens.Any(t => t.Name is not null || t.Error is not null)) return null;
            if (allowed) Collect(tokens, JsonPath(manifest, path), names!, issues!);
            else issues!.Add(new PlaceholderIssue(JsonPath(manifest, path), PlacementMessage));
            return null;
        }
        if (tokens.Any(t => t.Name is not null || t.Error is not null) && !allowed) return null; // stays as written: refused before, never substituted
        var result = Render(tokens, values, keepEscaped: false);
        return encoded ? Convert.ToBase64String(Utf8.GetBytes(result)) : result;
    }

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The UTF-8 text of a base64 value; false for anything else (binary data is left alone).</summary>
    private static bool TryDecode(string base64, out string text)
    {
        text = "";
        var buffer = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, buffer, out var length)) return false;
        try
        {
            text = Utf8.GetString(buffer, 0, length);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static void Collect(IReadOnlyList<Token> tokens, string path, ISet<string> names, List<PlaceholderIssue> issues)
    {
        foreach (var token in tokens)
        {
            if (token.Name is not null) names.Add(token.Name);
            else if (token.Error is not null) issues.Add(new PlaceholderIssue(path, token.Error));
        }
    }

    /// <summary>The text with references replaced; <paramref name="keepEscaped"/> writes every <c>${{</c> of the result as <c>$${{</c>.</summary>
    private static string Render(IReadOnlyList<Token> tokens, IReadOnlyDictionary<string, string> values, bool keepEscaped)
    {
        var result = new StringBuilder();
        foreach (var token in tokens)
        {
            string piece;
            if (token.Error is not null)
            {
                piece = token.Raw!; // malformed: kept as written
            }
            else if (token.Name is null)
            {
                piece = token.Text!;
            }
            else if (!values.TryGetValue(token.Name, out piece!))
            {
                throw new SecretPlaceholderException($"Secret {token.Name} is not available.");
            }
            result.Append(keepEscaped ? piece.Replace(Open, Escape, StringComparison.Ordinal) : piece);
        }
        return result.ToString();
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var literal = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, Escape, 0, Escape.Length) == 0)
            {
                literal.Append(Open);
                i += Escape.Length;
                continue;
            }
            if (string.CompareOrdinal(text, i, Open, 0, Open.Length) == 0)
            {
                var end = text.IndexOf(Close, i + Open.Length, StringComparison.Ordinal);
                if (end < 0)
                {
                    Flush();
                    tokens.Add(new Token(null, null, UnclosedMessage));
                    literal.Append(text, i, text.Length - i);
                    break;
                }
                Flush();
                tokens.Add(Parse(text[(i + Open.Length)..end]) with { Raw = text[i..(end + Close.Length)] });
                i = end + Close.Length;
                continue;
            }
            literal.Append(text[i]);
            i++;
        }
        Flush();
        return tokens;

        void Flush()
        {
            if (literal.Length == 0) return;
            tokens.Add(new Token(literal.ToString(), null, null));
            literal.Clear();
        }
    }

    private static Token Parse(string inner)
    {
        var content = inner.Trim();
        if (content.StartsWith(Prefix, StringComparison.Ordinal) && SecretNames.Pattern().IsMatch(content[Prefix.Length..]))
            return new Token(null, content[Prefix.Length..], null);
        var shown = $"{Open} {content} {Close}";
        return new Token(null, null, Canonical(content) is { } suggestion
            ? $"'{shown}' is not a secret reference. Did you mean {suggestion}?"
            : $"'{shown}' is not a secret reference. Write {Reference("NAME")} with an UPPER_SNAKE_CASE name.");
    }

    private static string JsonPath(Manifest manifest, List<string> path)
    {
        var text = new StringBuilder();
        foreach (var part in path)
        {
            if (part.StartsWith('[') || text.Length == 0) text.Append(part);
            else text.Append('.').Append(part);
        }
        return $"{manifest.Kind}/{manifest.Name} {text}";
    }
}

using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Manifests;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>A refused secret reference: where it is and why (never a value).</summary>
public sealed record PlaceholderIssue(string Path, string Message);

/// <summary>
/// What a source references: secret <see cref="Names"/>, <see cref="Variables"/>, and the references to refuse. Deconstructs
/// to the secret names and the issues.
/// </summary>
public sealed record PlaceholderScan(IReadOnlySet<string> Names, IReadOnlySet<string> Variables, IReadOnlyList<PlaceholderIssue> Issues)
{
    public void Deconstruct(out IReadOnlySet<string> names, out IReadOnlyList<PlaceholderIssue> issues) => (names, issues) = (Names, Issues);
}

/// <summary>
/// What rendered manifests reference: secret <see cref="Names"/> (in Secrets) and <see cref="Misplaced"/> secret references,
/// <see cref="Variables"/> and the <see cref="MisplacedVariables"/> (a key, an object's identity).
/// </summary>
public sealed record RenderedScan(IReadOnlySet<string> Names, IReadOnlySet<string> Variables, IReadOnlyList<PlaceholderIssue> Misplaced,
    IReadOnlyList<PlaceholderIssue> MisplacedVariables)
{
    public void Deconstruct(out IReadOnlySet<string> names, out IReadOnlyList<PlaceholderIssue> misplaced) => (names, misplaced) = (Names, Misplaced);
}

/// <summary>A reference that cannot be resolved at render time (validated sources never throw it).</summary>
public sealed class SecretPlaceholderException(string message) : Exception(message);

/// <summary>
/// <c>${{ secrets.NAME }}</c> references in Helm values and YAML manifests. They are found and replaced on parsed YAML
/// string scalars, never on raw text, so a value with quotes, newlines or <c>: </c> cannot change the document's
/// structure; a replaced scalar is always a string. <c>$${{</c> is a literal <c>${{</c>. Helm values accept references in
/// any string value (not keys); manifests only in <c>stringData</c> values of a core <c>kind: Secret</c>. Rendered
/// manifests (a chart's own values and templates, after helm) also accept them in the base64 <c>data</c> values of a
/// Secret (<c>b64enc</c>): <see cref="ScanRendered"/> finds them, <see cref="SubstituteManifests"/> replaces them.
/// <para>
/// <c>${{ vars.NAME }}</c> (workspace variables, not secret) is replaced in the same pass. It may stand in any string value
/// of a manifest except the object's identity (<c>apiVersion</c>, <c>kind</c>, <c>metadata.name</c>,
/// <c>metadata.namespace</c>), which is read before the values are known. The two kinds never mix: a variable name is
/// looked up among variables only, and a replaced value is never read again, so a variable cannot lead to a secret.
/// </para>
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
    public const string VariablePrefix = "vars.";
    private const string LegacyPrefix = "secret.";
    private const string SingularVariablePrefix = "var.";
    private const string ApiVersionField = "apiVersion";
    private const string KindField = "kind";
    private const string KeyMessage = "A secret reference cannot be a key; put it in a value.";
    private const string PlacementMessage =
        "Secret references are allowed only in stringData of a kind: Secret object. Put the value there and read it with secretKeyRef or envFrom.";
    private const string VariableKeyMessage = "A variable cannot be a key; put it in a value.";
    private const string VariableIdentityMessage =
        "A variable cannot be used in apiVersion, kind, metadata.name or metadata.namespace.";
    private const string VariableDataMessage =
        "The data of a Secret is base64: a variable there would not be replaced. Put the value in stringData.";
    private const char ValueSeparator = '\u0001'; // a variable's value holds no control character but tab and line feed
    private const string UnclosedMessage = "Unclosed secret reference: it needs a closing }}.";

    /// <summary>
    /// One piece of a scalar: literal text, a valid reference (<see cref="Name"/>), or a malformed one (<see cref="Raw"/> =
    /// as written). <see cref="IsVariable"/>: the reference is (or was meant as) a variable.
    /// </summary>
    private readonly record struct Token(string? Text, string? Name, string? Error, string? Raw = null, bool IsVariable = false)
    {
        public bool IsSecretName => Name is not null && !IsVariable;
        public bool IsVariableName => Name is not null && IsVariable;
    }

    /// <summary>What a scan collects.</summary>
    private sealed class Found
    {
        public SortedSet<string> Names { get; } = new(StringComparer.Ordinal);
        public SortedSet<string> Variables { get; } = new(StringComparer.Ordinal);
        public List<PlaceholderIssue> Issues { get; } = [];
        /// <summary>Rendered manifests only; on save every issue is in <see cref="Issues"/>.</summary>
        public List<PlaceholderIssue> VariableIssues { get; } = [];

        public void Add(Token token, string path)
        {
            if (token.IsVariableName) Variables.Add(token.Name!);
            else if (token.Name is not null) Names.Add(token.Name);
            else if (token.Error is not null) Issues.Add(new PlaceholderIssue(path, token.Error));
        }

        public PlaceholderScan Scan() => new(Names, Variables, Issues);
    }

    /// <summary>The values a rewrite uses, one set per kind.</summary>
    /// <param name="Written">Receives the keys of <c>data</c> / <c>stringData</c> that got a variable (<see cref="Manifest.VariableKeys"/>).</param>
    private sealed record Replacements(IReadOnlyDictionary<string, string> Secrets, IReadOnlyDictionary<string, string>? Variables,
        Dictionary<string, string>? Written = null);

    /// <summary>Variable values as one text, in order (for <see cref="Manifest.VariableKeys"/> and the checksum).</summary>
    internal static string JoinValues(IEnumerable<string> values) => string.Join(ValueSeparator, values);

    /// <summary>The canonical spelling for a malformed reference's content, e.g. <c>secret.db-password</c> → <c>${{ secrets.DB_PASSWORD }}</c>.</summary>
    public static string? Canonical(string inner)
    {
        var name = inner.Trim();
        if (VariableName(name) is { } variable)
            return SecretNames.Normalize(variable) is { } canonicalVariable ? VariableReference(canonicalVariable) : null;
        if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) name = name[Prefix.Length..];
        else if (name.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase)) name = name[LegacyPrefix.Length..];
        return SecretNames.Normalize(name) is { } canonical ? Reference(canonical) : null;
    }

    /// <summary>The reference to write for <paramref name="name"/>: <c>${{ secrets.NAME }}</c>.</summary>
    public static string Reference(string name) => $"{Open} {Prefix}{name} {Close}";

    /// <summary>The reference to write for the variable <paramref name="name"/>: <c>${{ vars.NAME }}</c>.</summary>
    public static string VariableReference(string name) => $"{Open} {VariablePrefix}{name} {Close}";

    /// <summary>What follows <c>vars.</c> (or the mistyped <c>var.</c>, any case); null when the content names no variable.</summary>
    private static string? VariableName(string content) =>
        content.StartsWith(VariablePrefix, StringComparison.OrdinalIgnoreCase) ? content[VariablePrefix.Length..]
        : content.StartsWith(SingularVariablePrefix, StringComparison.OrdinalIgnoreCase) ? content[SingularVariablePrefix.Length..]
        : null;

    public static PlaceholderScan ScanValues(string valuesYaml)
    {
        var found = new Found();
        if (!valuesYaml.Contains(Open, StringComparison.Ordinal)) return found.Scan();
        YamlStream stream;
        try
        {
            stream = YamlLimits.Load(valuesYaml);
        }
        catch (YamlException)
        {
            return found.Scan(); // the values validator reports the YAML error
        }
        foreach (var document in stream.Documents)
            Walk(document.RootNode, "", found, rewrite: null);
        return found.Scan();
    }

    public static PlaceholderScan ScanManifests(IReadOnlyList<Manifest> manifests)
    {
        var found = new Found();
        foreach (var manifest in manifests)
            WalkJson(manifest, manifest.Body, [], found, values: null, rendered: false);
        return found.Scan();
    }

    /// <summary>
    /// Run time, on rendered manifests (any source): the names referenced in a Secret's <c>stringData</c> or (base64
    /// decoded) <c>data</c> values, and every valid reference anywhere else (<c>Misplaced</c>: the run refuses it rather
    /// than deploy the literal text). Variables: those in a value, and the ones in a key or an object's identity
    /// (<c>MisplacedVariables</c>, refused the same way). Malformed references (<c>${{ github.sha }}</c>) are neither: they stay as written.
    /// </summary>
    public static RenderedScan ScanRendered(IReadOnlyList<Manifest> manifests)
    {
        var found = new Found();
        foreach (var manifest in manifests.Where(MayHoldReference))
            WalkJson(manifest, manifest.Body, [], found, values: null, rendered: true);
        return new RenderedScan(found.Names, found.Variables, found.Issues, found.VariableIssues);
    }

    /// <summary>
    /// The values YAML with every reference replaced (input returned as is when it holds none). Run time is lenient: what
    /// <see cref="ScanValues"/> reports (a malformed <c>${{ … }}</c>, a reference in a key) stays as written, so a source
    /// saved before secrets existed (e.g. a CI config with <c>${{ github.sha }}</c>) still deploys.
    /// </summary>
    /// <remarks>
    /// <paramref name="keepEscaped"/> (values handed to helm): every <c>${{</c> in the result, whether from an escape, a
    /// malformed reference or a replaced value, is written as <c>$${{</c>, so the pass over the rendered manifests
    /// (<see cref="SubstituteManifests"/>) only resolves references the chart itself wrote and turns these back into
    /// <c>${{</c>. A value a template transforms (<c>sha256sum</c>) keeps the escape; <c>b64enc</c> in a Secret does not.
    /// </remarks>
    public static string SubstituteValues(string valuesYaml, IReadOnlyDictionary<string, string> values, bool keepEscaped = false,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        if (!valuesYaml.Contains(Open, StringComparison.Ordinal)) return valuesYaml;
        var stream = YamlLimits.Load(valuesYaml);
        foreach (var document in stream.Documents)
            Walk(document.RootNode, "", null, new Replacements(values, variables), keepEscaped);
        using var writer = new StringWriter();
        stream.Save(writer, assignAnchors: false);
        return writer.ToString();
    }

    /// <summary>
    /// Copies of the rendered manifests with references in a Secret's <c>stringData</c> and (base64, re-encoded) <c>data</c>
    /// values replaced, and escapes unescaped. Lenient like <see cref="SubstituteValues"/>: a reference anywhere else stays
    /// as written (never substituted, so no value leaks; the run refuses those first, <see cref="ScanRendered"/>).
    /// Variables are replaced in every string value but an object's identity.
    /// </summary>
    public static IReadOnlyList<Manifest> SubstituteManifests(IReadOnlyList<Manifest> manifests, IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        return manifests.Select(m =>
        {
            if (!MayHoldReference(m)) return m;
            var body = (JsonObject)m.Body.DeepClone();
            var written = new Dictionary<string, string>(StringComparer.Ordinal);
            WalkJson(m, body, [], null, new Replacements(values, variables, written), rendered: true);
            return m with { Body = body, VariableKeys = written.Count > 0 ? written : null };
        }).ToList();
    }

    /// <summary>Text holding <c>${{</c>, or a core Secret (its <c>data</c> is base64: the text cannot show it).</summary>
    private static bool MayHoldReference(Manifest manifest) =>
        IsCoreSecret(manifest) || manifest.Body.ToJsonString().Contains(Open, StringComparison.Ordinal);

    private static bool IsCoreSecret(Manifest manifest) => manifest.Kind == SecretKind && manifest.Group.Length == 0;

    /// <summary>Scans (<paramref name="found"/> set) or rewrites (<paramref name="rewrite"/> set) a YAML node tree.</summary>
    private static void Walk(YamlNode node, string path, Found? found, Replacements? rewrite, bool keepEscaped = false)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                foreach (var (key, value) in mapping.Children)
                {
                    var keyText = (key as YamlScalarNode)?.Value ?? "";
                    var childPath = path.Length == 0 ? keyText : $"{path}.{keyText}";
                    if (rewrite is null && Tokenize(keyText).Where(t => t.Name is not null || t.Error is not null).ToList() is { Count: > 0 } inKey)
                        found!.Issues.Add(new PlaceholderIssue(childPath, inKey.All(t => t.IsVariable) ? VariableKeyMessage : KeyMessage));
                    Walk(value, childPath, found, rewrite, keepEscaped);
                }
                break;
            case YamlSequenceNode sequence:
                for (var i = 0; i < sequence.Children.Count; i++)
                    Walk(sequence.Children[i], $"{path}[{i}]", found, rewrite, keepEscaped);
                break;
            case YamlScalarNode scalar when scalar.Value is { } text && text.Contains(Open, StringComparison.Ordinal):
                if (rewrite is null)
                {
                    foreach (var token in Tokenize(text)) found!.Add(token, path);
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
    /// Validates (save), scans (<paramref name="rendered"/>: names and misplaced references) or rewrites
    /// (<paramref name="values"/> set) a manifest body.
    /// </summary>
    private static void WalkJson(Manifest manifest, JsonNode? node, List<string> path, Found? found, Replacements? values, bool rendered)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj.ToList())
                {
                    path.Add(key);
                    if (values is null) ScanKey(manifest, path, key, found!, rendered);
                    if (child is JsonValue leaf && leaf.TryGetValue<string>(out var text))
                    {
                        if (Visit(manifest, path, text, found, values, rendered) is { } replaced) obj[key] = replaced;
                    }
                    else
                    {
                        WalkJson(manifest, child, path, found, values, rendered);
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
                        if (Visit(manifest, path, text, found, values, rendered) is { } replaced) array[i] = replaced;
                    }
                    else
                    {
                        WalkJson(manifest, array[i], path, found, values, rendered);
                    }
                    path.RemoveAt(path.Count - 1);
                }
                break;
        }
    }

    private static void ScanKey(Manifest manifest, List<string> path, string key, Found found, bool rendered)
    {
        var tokens = Tokenize(key).Where(t => t.Name is not null || (!rendered && t.Error is not null)).ToList();
        if (tokens.Count == 0) return;
        if (tokens.Any(t => !t.IsVariable)) found.Issues.Add(new PlaceholderIssue(JsonPath(manifest, path), rendered ? PlacementMessage : KeyMessage));
        else (rendered ? found.VariableIssues : found.Issues).Add(new PlaceholderIssue(JsonPath(manifest, path), VariableKeyMessage));
    }

    /// <summary><c>apiVersion</c>, <c>kind</c>, <c>metadata.name</c>, <c>metadata.namespace</c>: <see cref="Manifest"/> already read them.</summary>
    private static bool IsIdentity(List<string> path) =>
        path is [ApiVersionField or KindField] or [Manifest.MetadataField, Manifest.NameField or Manifest.NamespaceField];

    /// <summary>Scans one string (returns null) or returns its replacement (null when unchanged).</summary>
    private static string? Visit(Manifest manifest, List<string> path, string text, Found? found, Replacements? values, bool rendered)
    {
        var secretValue = IsCoreSecret(manifest) && path.Count == 2;
        // Rendered Secret data is base64 (a chart's b64enc): references are looked for in the decoded text.
        var encoded = rendered && secretValue && path[0] == DataField;
        if (encoded)
        {
            if (!TryDecode(text, out var decoded))
            {
                if (values is null && text.Contains(Open, StringComparison.Ordinal) && Tokenize(text).Any(t => t.IsVariableName))
                    found!.VariableIssues.Add(new PlaceholderIssue(JsonPath(manifest, path), VariableDataMessage));
                return null;
            }
            text = decoded;
        }
        if (!text.Contains(Open, StringComparison.Ordinal)) return null;
        var tokens = Tokenize(text);
        var allowed = secretValue && (path[0] == StringDataField || encoded);
        if (values is null)
        {
            if (secretValue && !allowed && path[0] == DataField && tokens.Any(t => t.IsVariableName))
                found!.Issues.Add(new PlaceholderIssue(JsonPath(manifest, path), VariableDataMessage)); // on save: the text as written
            Scan(tokens, JsonPath(manifest, path), allowed, IsIdentity(path), found!, rendered);
            return null;
        }
        if (!allowed)
        {
            if (tokens.Any(t => t.IsSecretName)) return null; // stays as written: refused before, never substituted
            // Malformed only: as written, escapes included. Next to a variable it is kept by Render.
            if (tokens.Any(t => t.Error is not null) && !tokens.Any(t => t.IsVariableName)) return null;
            if (IsIdentity(path) && tokens.Any(t => t.IsVariableName)) return null; // refused before
        }
        var result = Render(tokens, values, keepEscaped: false);
        if (values.Written is { } written && path is [DataField or StringDataField, _] && tokens.Any(t => t.IsVariableName))
            written[path[1]] = JoinValues(tokens.Where(t => t.IsVariableName).Select(t => values.Variables![t.Name!]));
        return encoded ? Convert.ToBase64String(Utf8.GetBytes(result)) : result;
    }

    /// <param name="secretAllowed">A Secret's <c>stringData</c> / <c>data</c> value: the only place for a secret reference.</param>
    private static void Scan(IReadOnlyList<Token> tokens, string path, bool secretAllowed, bool identity, Found found, bool rendered)
    {
        if (!secretAllowed && tokens.Any(t => t.IsSecretName || (!rendered && t.Error is not null && !t.IsVariable)))
            found.Issues.Add(new PlaceholderIssue(path, PlacementMessage));
        if (identity && tokens.Any(t => t.IsVariable && (t.Name is not null || !rendered)))
        {
            (rendered ? found.VariableIssues : found.Issues).Add(new PlaceholderIssue(path, VariableIdentityMessage));
            return;
        }
        foreach (var token in tokens)
        {
            if (rendered && token.Name is null) continue; // malformed: stays as written
            if (secretAllowed || token.IsVariable) found.Add(token, path);
        }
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

    /// <summary>The text with references replaced; <paramref name="keepEscaped"/> writes every <c>${{</c> of the result as <c>$${{</c>.</summary>
    private static string Render(IReadOnlyList<Token> tokens, Replacements values, bool keepEscaped)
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
            else if (token.IsVariable)
            {
                // Only among the variables: a secret of the same name is never an answer.
                if (values.Variables is null || !values.Variables.TryGetValue(token.Name, out piece!))
                    throw new SecretPlaceholderException($"Variable {token.Name} is not available.");
            }
            else if (!values.Secrets.TryGetValue(token.Name, out piece!))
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
        if (content.StartsWith(VariablePrefix, StringComparison.Ordinal) && SecretNames.Pattern().IsMatch(content[VariablePrefix.Length..]))
            return new Token(null, content[VariablePrefix.Length..], null, IsVariable: true);
        var shown = $"{Open} {content} {Close}";
        if (VariableName(content) is not null)
        {
            return new Token(null, null, Canonical(content) is { } variable
                ? $"'{shown}' is not a variable reference. Did you mean {variable}?"
                : $"'{shown}' is not a variable reference. Write {VariableReference("NAME")} with an UPPER_SNAKE_CASE name.", IsVariable: true);
        }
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

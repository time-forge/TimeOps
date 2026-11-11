using System.Diagnostics.CodeAnalysis;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>
/// Replaces secret-store values in text (log lines, step and error messages) with <c>****</c>, longest first. Each value
/// is matched as written, in the escaped forms tools print it in (JSON / Go <c>%q</c>: <c>\"</c>, <c>\\</c>, <c>\n</c>,
/// <c>\r</c>, <c>\t</c>; Go <c>encoding/json</c> also <c>\u003c</c>, <c>\u003e</c>, <c>\u0026</c>), and line by line
/// (a key or certificate printed over several log lines). Forms shorter than <see cref="MinLength"/> are ignored
/// everywhere (too common to match safely).
/// </summary>
public sealed class ValueMask(IEnumerable<string> values)
{
    public const int MinLength = 4;
    public const string Masked = "****";
    private const char LineBreak = '\n';
    private const char CarriageReturn = '\r';

    /// <summary>Character escapes shared by JSON and Go <c>%q</c>; the backslash first, so later escapes are not doubled.</summary>
    private static readonly (string From, string To)[] Escapes =
        [("\\", "\\\\"), ("\"", "\\\""), ("\n", "\\n"), ("\r", "\\r"), ("\t", "\\t")];

    /// <summary>What Go's <c>encoding/json</c> (the Kubernetes API server) escapes on top.</summary>
    private static readonly (string From, string To)[] HtmlEscapes = [("<", "\\u003c"), (">", "\\u003e"), ("&", "\\u0026")];

    private readonly string[] _values = [.. values.SelectMany(Forms).Where(v => v.Length >= MinLength).Distinct(StringComparer.Ordinal)
        .OrderByDescending(v => v.Length)];

    /// <summary>The value, its escaped forms and its lines.</summary>
    private static IEnumerable<string> Forms(string value)
    {
        yield return value;
        var escaped = Escapes.Aggregate(value, (text, e) => text.Replace(e.From, e.To, StringComparison.Ordinal));
        yield return escaped;
        yield return HtmlEscapes.Aggregate(escaped, (text, e) => text.Replace(e.From, e.To, StringComparison.Ordinal));
        if (!value.Contains(LineBreak)) yield break;
        foreach (var line in value.Split(LineBreak))
        {
            yield return line.TrimEnd(CarriageReturn);
            yield return line.Trim();
        }
    }

    public static readonly ValueMask None = new([]);

    [return: NotNullIfNotNull(nameof(text))]
    public string? Mask(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var value in _values) text = text.Replace(value, Masked, StringComparison.Ordinal);
        return text;
    }

    /// <summary>
    /// True when <paramref name="text"/> is one of <paramref name="values"/> (any length) or contains one that is at least
    /// <see cref="MinLength"/> long: a short value is matched only as the whole text, never inside other text.
    /// </summary>
    public static bool Holds(string text, IEnumerable<string> values) =>
        values.Any(v => v.Length > 0 && (string.Equals(text, v, StringComparison.Ordinal)
                                         || (v.Length >= MinLength && text.Contains(v, StringComparison.Ordinal))));

    /// <summary>True when <paramref name="text"/> contains one of <paramref name="values"/> (each at least <see cref="MinLength"/> long).</summary>
    public static bool Contains(string text, IEnumerable<string> values) =>
        values.Any(v => v.Length >= MinLength && text.Contains(v, StringComparison.Ordinal));
}

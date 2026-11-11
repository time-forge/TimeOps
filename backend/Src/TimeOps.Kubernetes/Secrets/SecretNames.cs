using System.Text.RegularExpressions;

namespace TimeOps.Kubernetes.Secrets;

/// <summary>
/// The one naming convention for workspace secrets: UPPER_SNAKE_CASE. Input is trimmed, <c>-</c>, spaces and <c>.</c>
/// become <c>_</c>, repeated <c>_</c> collapse, letters are upper-cased; the result must match <see cref="Pattern"/>
/// (ASCII, no leading digit, at most <see cref="MaxLength"/> characters). The frontend mirrors this table.
/// </summary>
public static partial class SecretNames
{
    public const int MaxLength = 100;

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,99}$")]
    public static partial Regex Pattern();

    [GeneratedRegex("_+")]
    private static partial Regex Underscores();

    /// <summary>The canonical name, or null when the input cannot become one.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null) return null;
        var name = input.Trim().Replace('-', '_').Replace(' ', '_').Replace('.', '_');
        name = Underscores().Replace(name, "_").ToUpperInvariant();
        return Pattern().IsMatch(name) ? name : null;
    }
}

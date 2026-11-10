using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// Expands <c>$TIMEOPS_X</c>, <c>${TIMEOPS_X}</c> and <c>${TIMEOPS_X:-fallback}</c> in module arguments, on the engine
/// side (no shell involved). Only <c>TIMEOPS_</c> names are touched: <c>$HOME</c>, <c>$(…)</c>, <c>$$</c> stay literal;
/// <c>$$TIMEOPS_</c> writes a literal <c>$TIMEOPS_</c>. An unknown <c>TIMEOPS_</c> name expands to empty.
/// </summary>
public static partial class ValueExpander
{
    [GeneratedRegex(@"\$\$(?=TIMEOPS_)|\$\{(TIMEOPS_[A-Z0-9_]+)(?::-([^}]*))?\}|\$(TIMEOPS_[A-Z0-9_]+)")]
    private static partial Regex ReferenceRegex();

    public static string Expand(string text, IReadOnlyDictionary<string, string> env) =>
        ReferenceRegex().Replace(text, match =>
        {
            if (match.Value == "$$") return "$";
            var name = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[3].Value;
            var value = env.GetValueOrDefault(name);
            if (string.IsNullOrEmpty(value) && match.Groups[2].Success) return Expand(match.Groups[2].Value, env);
            return value ?? "";
        });
}

using System.Text;

namespace TimeOps.Docker;

/// <summary>
/// The env file TimeOps writes next to a compose file (<c>.timeops.env</c>): one <c>NAME="value"</c> line per variable,
/// always double quoted, escaping <c>\</c>, <c>"</c>, <c>$</c> (as <c>$$</c>) and newlines (as <c>\n</c>). Checked against
/// Compose 2.32: values with quotes, <c>$</c>, backticks, <c>${…}</c>, <c>#</c>, tabs and newlines reach the container byte
/// for byte. Compose has no escape for a carriage return, so a value holding one is refused.
/// </summary>
public static class ComposeEnvFile
{
    /// <summary>Prefix of the variables secret references become (<c>${{ secrets.DB }}</c> → <c>${TIMEOPS_SECRET_DB}</c>).</summary>
    public const string SecretPrefix = "TIMEOPS_SECRET_";

    /// <summary>The name of a secret's variable (names are UPPER_SNAKE_CASE already).</summary>
    public static string Variable(string secretName) => SecretPrefix + secretName;

    /// <summary>Prefix of the variables workspace variable references become (<c>${{ vars.API_URL }}</c> → <c>${TIMEOPS_VAR_API_URL}</c>).</summary>
    public const string VariablePrefix = "TIMEOPS_VAR_";

    /// <summary>The compose variable of a workspace variable (names are UPPER_SNAKE_CASE already).</summary>
    public static string WorkspaceVariable(string name) => VariablePrefix + name;

    /// <summary>Prefix of the variables a template's stored secret inputs become (<c>password</c> → <c>${TIMEOPS_INPUT_PASSWORD}</c>).</summary>
    public const string InputPrefix = "TIMEOPS_INPUT_";

    /// <summary>The name of a template input's variable (input names are lower snake case).</summary>
    public static string InputVariable(string inputName) => InputPrefix + inputName.ToUpperInvariant();

    /// <summary>True when compose's env file can hold <paramref name="value"/> (no carriage return).</summary>
    public static bool CanHold(string value) => !value.Contains('\r');

    /// <summary>The file's text, variables in name order.</summary>
    /// <exception cref="ArgumentException">A value holds a carriage return (<see cref="CanHold"/>).</exception>
    public static string Format(IReadOnlyDictionary<string, string> variables)
    {
        var text = new StringBuilder();
        foreach (var (name, value) in variables.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            if (!CanHold(value)) throw new ArgumentException($"The value of {name} holds a carriage return.", nameof(variables));
            text.Append(name).Append("=\"")
                .Append(value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "$$").Replace("\n", "\\n"))
                .Append("\"\n");
        }
        return text.ToString();
    }
}

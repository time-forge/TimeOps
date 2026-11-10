using System.Text;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// Runs a fixed POSIX script whatever the login shell is (bash, zsh, fish): the script travels base64-encoded and is
/// decoded and piped into <c>sh</c>. Scripts are engine constants; no user input is ever part of them.
/// </summary>
internal static class RemoteScript
{
    public const string Shell = "sh";

    /// <summary>Root via non-interactive sudo (fails instead of prompting when a password would be needed).</summary>
    public const string Sudo = "sudo -n sh";

    public static string Command(string script, string interpreter = Shell) =>
        $"echo {Convert.ToBase64String(Encoding.UTF8.GetBytes(script.ReplaceLineEndings("\n")))} | base64 -d | {interpreter}";

    /// <summary>Every value of a repeated "key=value" line, in output order (e.g. one per disk).</summary>
    public static IReadOnlyList<string> Values(string output, string key)
    {
        var prefix = key + "=";
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..])
            .ToList();
    }

    /// <summary>Cuts a value from the remote side to <paramref name="max"/> characters (columns are bounded).</summary>
    public static string Bound(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>Splits "key=value" lines; the first '=' separates, values keep their own '='.</summary>
    public static IReadOnlyDictionary<string, string> KeyValues(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0) values[line[..separator]] = line[(separator + 1)..].Trim();
        }
        return values;
    }
}

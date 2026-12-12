using System.Text;
using System.Text.RegularExpressions;

namespace TimeOps.Builds;

/// <summary>
/// <c>.dockerignore</c> with Docker's rules: one pattern per line, <c>#</c> comments, a leading <c>/</c> ignored, <c>*</c> and
/// <c>?</c> within a path segment, <c>**</c> across segments, <c>[...]</c> classes, <c>!</c> re-includes; the last matching
/// pattern wins, and a pattern matching a parent directory matches everything under it.
/// </summary>
internal sealed class DockerIgnore
{
    public const string FileName = ".dockerignore";
    private const char Comment = '#';
    private const char Exception = '!';
    private const char Separator = '/';

    private readonly IReadOnlyList<(Regex Pattern, bool Exclusion)> _patterns;

    private DockerIgnore(IReadOnlyList<(Regex, bool)> patterns) => _patterns = patterns;

    public static DockerIgnore Empty { get; } = new([]);

    /// <summary>True when a <c>!</c> pattern exists: an excluded directory may still hold included files, so it is walked.</summary>
    public bool HasExceptions => _patterns.Any(p => p.Exclusion);

    public static DockerIgnore Parse(string text)
    {
        var patterns = new List<(Regex, bool)>();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == Comment) continue;
            var exclusion = line[0] == Exception;
            if (exclusion) line = line[1..].Trim();
            line = Clean(line);
            if (line.Length == 0) continue;
            patterns.Add((new Regex(ToRegex(line), RegexOptions.CultureInvariant), exclusion));
        }
        return new DockerIgnore(patterns);
    }

    /// <summary>Whether <paramref name="relativePath"/> (forward slashes, no leading <c>/</c>) is left out of the context.</summary>
    public bool IsExcluded(string relativePath)
    {
        var excluded = false;
        foreach (var (pattern, exclusion) in _patterns)
        {
            // An exception can only change an excluded path; skipping it is Docker's own shortcut.
            if (exclusion && !excluded) continue;
            if (MatchesOrParentMatches(pattern, relativePath)) excluded = !exclusion;
        }
        return excluded;
    }

    private static bool MatchesOrParentMatches(Regex pattern, string path)
    {
        if (pattern.IsMatch(path)) return true;
        for (var i = path.IndexOf(Separator); i > 0; i = path.IndexOf(Separator, i + 1))
            if (pattern.IsMatch(path[..i])) return true;
        return false;
    }

    /// <summary>Like Go's <c>filepath.Clean</c> for a relative pattern: no leading <c>/</c>, no <c>.</c> or empty segments, <c>..</c> resolved.</summary>
    private static string Clean(string pattern)
    {
        var parts = new List<string>();
        foreach (var part in pattern.Split(Separator))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return string.Join(Separator, parts);
    }

    private static string ToRegex(string pattern)
    {
        var regex = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            switch (c)
            {
                case '*' when i + 1 < pattern.Length && pattern[i + 1] == '*':
                    i++;
                    if (i + 1 < pattern.Length && pattern[i + 1] == Separator)
                    {
                        i++;
                        regex.Append("(?:.*/)?"); // "**/" = zero or more directories
                    }
                    else
                    {
                        regex.Append(".*");
                    }
                    break;
                case '*':
                    regex.Append("[^/]*");
                    break;
                case '?':
                    regex.Append("[^/]");
                    break;
                case '[':
                    var end = pattern.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        regex.Append(@"\[");
                        break;
                    }
                    // Go's filepath.Match: "^" negates (as in .NET), "!" is a plain character.
                    regex.Append('[').Append(pattern[(i + 1)..end].Replace(@"\", @"\\")).Append(']');
                    i = end;
                    break;
                case '\\' when i + 1 < pattern.Length:
                    i++;
                    regex.Append(Regex.Escape(pattern[i].ToString()));
                    break;
                default:
                    regex.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }
        return regex.Append('$').ToString();
    }
}

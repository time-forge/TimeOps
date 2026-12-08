using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// A Docker volume, by name: what <c>docker volume</c> accepts (letters, digits, <c>_ . -</c>, starting with a letter or
/// digit). Checked before it reaches the Docker API, where it travels URL-encoded in the path.
/// </summary>
public static partial class VolumeRef
{
    public const int MaxLength = 255;

    public static bool IsValid(string? name) => name is { Length: > 0 and <= MaxLength } && Pattern().IsMatch(name);

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]*\z")]
    private static partial Regex Pattern();
}

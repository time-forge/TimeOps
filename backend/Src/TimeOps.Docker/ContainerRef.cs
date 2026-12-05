using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// A container on a Docker host, by name or id: what <c>docker</c> accepts (letters, digits, <c>_ . -</c>, starting with a
/// letter or digit). Checked before it reaches a script, where it travels base64-encoded anyway.
/// </summary>
public static partial class ContainerRef
{
    public const int MaxLength = 255;

    public static bool IsValid(string? reference) => reference is { Length: > 0 and <= MaxLength } && Pattern().IsMatch(reference);

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]*\z")]
    private static partial Regex Pattern();
}

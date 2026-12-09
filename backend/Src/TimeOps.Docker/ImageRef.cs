using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// An image of a Docker host, by id only (<c>sha256:</c> and 64 hex digits, as the API lists it): a tag may name several
/// images over time and holds a '/', which the API path would read as a separator.
/// </summary>
public static partial class ImageRef
{
    public const int MaxLength = 71;

    public static bool IsValid(string? id) => id is { Length: MaxLength } && Pattern().IsMatch(id);

    [GeneratedRegex("^sha256:[a-f0-9]{64}\\z")]
    private static partial Regex Pattern();
}

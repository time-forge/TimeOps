using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// A network of a Docker host, by id only (12 to 64 hex digits, as the API lists it or shortened): a name can be taken by
/// a new network later; an id cannot.
/// </summary>
public static partial class NetworkRef
{
    public const int MinLength = 12;
    public const int MaxLength = 64;

    public static bool IsValid(string? id) => id is { Length: >= MinLength and <= MaxLength } && Pattern().IsMatch(id);

    [GeneratedRegex("^[a-f0-9]+\\z")]
    private static partial Regex Pattern();
}

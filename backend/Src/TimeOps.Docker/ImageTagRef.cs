using System.Text.RegularExpressions;

namespace TimeOps.Docker;

/// <summary>
/// An image reference with a tag (<c>[registry[:port]/]name:tag</c>, name lower case), as Docker's grammar (simplified, no
/// digest). The one check before a reference reaches the Docker API: in a URL path (escaped) or a query value.
/// </summary>
public static partial class ImageTagRef
{
    public const int MaxLength = 255;

    public static bool IsValid(string? reference) => reference is { Length: > 0 and <= MaxLength } && Pattern().IsMatch(reference);

    /// <summary>The repository and the tag (the ':' after the last '/'); call only on a valid reference.</summary>
    public static (string Repository, string Tag) Split(string reference)
    {
        var at = reference.LastIndexOf(':');
        return (reference[..at], reference[(at + 1)..]);
    }

    [GeneratedRegex(@"^(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?)*(?::[0-9]{1,5})?/)?[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)*:[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z")]
    private static partial Regex Pattern();
}

using System.Text.RegularExpressions;

namespace TimeOps.Sources.Git;

/// <summary>
/// Maps git's (masked, <c>LC_ALL=C</c>) stderr to an error kind. Quoted text and URLs are removed first, so a
/// repository named <c>openssl</c> or <c>timed-out</c> never matches a pattern. Order: authentication, network, not found.
/// </summary>
internal static partial class GitErrorClassifier
{
    private const string Blank = " ";

    private static readonly string[] Authentication =
    [
        "authentication failed", "could not read username", "could not read password", "returned error: 401",
        "returned error: 403", "invalid username or password", "access denied",
    ];

    private static readonly string[] NotFound =
    [
        "repository not found", "returned error: 404", "does not appear to be a git repository", "not found",
    ];

    private static readonly string[] Network =
    [
        "could not resolve host", "connection refused", "failed to connect", "operation timed out", "connection timed out",
        "network is unreachable", "connection reset", "ssl certificate", "ssl connect", "ssl_error", "gnutls", "tls connection",
    ];

    [GeneratedRegex(@"'[^']*'|""[^""]*""|\S+://\S+")]
    private static partial Regex QuotedOrUrl();

    public static SourceErrorKind Classify(string stderr)
    {
        var text = QuotedOrUrl().Replace(stderr, Blank).ToLowerInvariant();
        if (Authentication.Any(p => text.Contains(p, StringComparison.Ordinal))) return SourceErrorKind.AuthenticationFailed;
        if (Network.Any(p => text.Contains(p, StringComparison.Ordinal))) return SourceErrorKind.Unreachable;
        if (NotFound.Any(p => text.Contains(p, StringComparison.Ordinal))) return SourceErrorKind.RepositoryNotFound;
        return SourceErrorKind.Failed;
    }
}

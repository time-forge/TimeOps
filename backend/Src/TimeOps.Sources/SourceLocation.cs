using System.Security.Cryptography;
using System.Text;

namespace TimeOps.Sources;

/// <summary>
/// A repository URL plus the caller's cache scope (the workspace id). The cache key includes the scope, so a private
/// repository fetched with one tenant's credentials is never served to another.
/// </summary>
public sealed class SourceLocation
{
    public const int UrlMaxLength = 500;
    public const int CacheKeyLength = 32;
    private const string GitSuffix = ".git";
    private const char Slash = '/';
    private const string KeySeparator = "\n";

    private SourceLocation(string url, string normalizedUrl, string cacheScope, string scheme, string host, string cacheKey)
    {
        Url = url;
        NormalizedUrl = normalizedUrl;
        CacheScope = cacheScope;
        Scheme = scheme;
        Host = host;
        CacheKey = cacheKey;
    }

    /// <summary>The URL as given; used for fetching.</summary>
    public string Url { get; }

    /// <summary>Lowercase scheme and host, no trailing '/' or '.git'; part of the cache key.</summary>
    public string NormalizedUrl { get; }

    public string CacheScope { get; }
    public string Scheme { get; }

    /// <summary>Lowercase host (with port when not default); empty for file URLs.</summary>
    public string Host { get; }

    /// <summary>First 32 hex characters of SHA-256(scope + "\n" + normalized URL).</summary>
    public string CacheKey { get; }

    public static SourceLocation Parse(string url, string cacheScope, SourcesOptions options)
    {
        if (string.IsNullOrWhiteSpace(cacheScope)) throw Invalid("A cache scope is required.");
        if (string.IsNullOrEmpty(url) || url.Length > UrlMaxLength || url[0] == '-'
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw Invalid("The repository URL is not a valid absolute URL.");
        if (!options.AllowedSchemes.Contains(uri.Scheme, StringComparer.Ordinal))
            throw Invalid($"The repository URL must use {string.Join(" or ", options.AllowedSchemes)}.");
        if (uri.UserInfo.Length > 0) throw Invalid("Put credentials in the repository's credentials, not in the URL.");
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0) throw Invalid("The repository URL must not have a query or fragment.");

        var host = uri.IsDefaultPort ? uri.Host.ToLowerInvariant() : $"{uri.Host.ToLowerInvariant()}:{uri.Port}";
        var path = uri.AbsolutePath.TrimEnd(Slash);
        if (path.EndsWith(GitSuffix, StringComparison.OrdinalIgnoreCase)) path = path[..^GitSuffix.Length];
        var normalized = $"{uri.Scheme}://{host}{path}";
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cacheScope + KeySeparator + normalized)))[..CacheKeyLength];
        return new SourceLocation(url, normalized, cacheScope, uri.Scheme, host, key);
    }

    public override string ToString() => NormalizedUrl;

    private static SourceException Invalid(string message) => new(SourceErrorKind.InvalidInput, message);
}

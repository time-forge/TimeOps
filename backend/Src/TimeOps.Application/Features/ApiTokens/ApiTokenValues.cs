using System.Buffers.Text;
using System.Security.Cryptography;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ApiTokens;

/// <summary>Token values: <c>tops_</c> + Base64url of 32 random bytes (48 characters), stored as SHA-256 hex.</summary>
public static class ApiTokenValues
{
    public const int RandomBytes = 32;

    /// <summary><see cref="ApiToken.TokenPrefix"/> + 43 Base64url characters.</summary>
    public static readonly int Length = ApiToken.TokenPrefix.Length + Base64Url.GetEncodedLength(RandomBytes);

    public static string Generate() => ApiToken.TokenPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(RandomBytes));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    /// <summary>Shape check before any database lookup.</summary>
    public static bool IsWellFormed(string token) =>
        token.Length == Length && token.StartsWith(ApiToken.TokenPrefix, StringComparison.Ordinal)
        && token.AsSpan(ApiToken.TokenPrefix.Length).IndexOfAnyExcept(Base64UrlAlphabet) < 0;

    private static readonly System.Buffers.SearchValues<char> Base64UrlAlphabet =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
}

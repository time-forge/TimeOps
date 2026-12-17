using System.Security.Cryptography;
using System.Text;

namespace TimeOps.Security.TwoFactor;

/// <summary>
/// Codes that replace the authenticator app once each. 80 random bits: a plain SHA-256 is enough to store them, because even
/// someone with a copy of the database cannot try that many (50 bits would fall to one graphics card within hours).
/// </summary>
public static class RecoveryCodes
{
    public const int Count = 10;

    /// <summary>SHA-256, lowercase hex.</summary>
    public const int HashLength = 64;

    private const int Groups = 4;
    private const int GroupLength = 4;
    private const char Separator = '-';

    /// <summary>Crockford's letters: no I, L, O or U, which are easy to misread on paper.</summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>New codes, <c>XXXX-XXXX-XXXX-XXXX</c>. Shown once; only <see cref="Hash"/> is stored.</summary>
    public static IReadOnlyList<string> Create()
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        while (codes.Count < Count)
            codes.Add(string.Join(Separator, Enumerable.Range(0, Groups).Select(_ => RandomNumberGenerator.GetString(Alphabet, GroupLength))));
        return [.. codes];
    }

    /// <summary>The same for every way to type a code: case, spaces and dashes do not count.</summary>
    public static string Hash(string code)
    {
        var plain = string.Concat(code.Where(c => c != Separator && !char.IsWhiteSpace(c))).ToUpperInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(plain)));
    }
}

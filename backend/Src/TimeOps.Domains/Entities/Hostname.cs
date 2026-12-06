using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A DNS hostname a proxy routes (spec 2026-12-05-docker-domains-design): lowercase, IDN as punycode, no scheme, port,
/// path, trailing dot, wildcard or IP address. The only way to build one is <see cref="TryParse"/>, so a stored hostname
/// is always valid. Shared by every runtime (Docker hosts now, clusters later).
/// </summary>
public readonly partial record struct Hostname
{
    public const int MaxLength = 253;
    public const int LabelMaxLength = 63;
    /// <summary>The shared wildcard DNS service generated domains use (<c>&lt;name&gt;.&lt;a-b-c-d&gt;.sslip.io</c>).</summary>
    public const string SslipSuffix = ".sslip.io";
    private const string Localhost = "localhost";
    private const char Dot = '.';

    public const string EmptyProblem = "is required";
    public const string TooLongProblem = "is longer than 253 characters";
    public const string SchemeProblem = "must be a hostname only: no scheme (https://), port, path or query";
    public const string WildcardProblem = "cannot be a wildcard (*.) yet";
    public const string AddressProblem = "must be a hostname, not an IP address";
    public const string LabelProblem = "must be DNS labels of letters, digits and '-' (at most 63 each), separated by dots";
    public const string SingleLabelProblem = "must have at least two labels (e.g. shop.example.com)";

    private Hostname(string value) => Value = value;

    public string Value { get; }

    /// <summary>A generated <c>sslip.io</c> name (HTTP only, DNS check skipped).</summary>
    public bool IsSslip => Value.EndsWith(SslipSuffix, StringComparison.Ordinal);

    public override string ToString() => Value;

    /// <summary>Normalizes (trim, lowercase, one trailing dot dropped, IDN → punycode) and validates.</summary>
    /// <param name="problem">Why the input is refused (a phrase after the field name); null when it is valid.</param>
    public static bool TryParse(string? input, out Hostname host, out string? problem)
    {
        host = default;
        var text = input?.Trim() ?? "";
        if (text.Length == 0) return Fail(EmptyProblem, out problem);
        if (text.Contains("://", StringComparison.Ordinal) || text.IndexOfAny([':', '/', '?', '#', '@', ' ']) >= 0)
            return IPAddress.TryParse(text.Trim('[', ']'), out _) ? Fail(AddressProblem, out problem) : Fail(SchemeProblem, out problem);
        if (text.StartsWith('*')) return Fail(WildcardProblem, out problem);
        if (text.EndsWith(Dot)) text = text[..^1];
        if (IPAddress.TryParse(text, out _)) return Fail(AddressProblem, out problem);
        if (text.Length > MaxLength) return Fail(TooLongProblem, out problem);

        string ascii;
        try
        {
            ascii = new IdnMapping().GetAscii(text).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return Fail(LabelProblem, out problem);
        }
        if (ascii.Length > MaxLength) return Fail(TooLongProblem, out problem);
        var labels = ascii.Split(Dot);
        if (labels.Any(l => !Label().IsMatch(l))) return Fail(LabelProblem, out problem);
        if (labels.Length < 2 || ascii == Localhost) return Fail(SingleLabelProblem, out problem);
        if (labels[^1].All(char.IsAsciiDigit)) return Fail(AddressProblem, out problem);

        host = new Hostname(ascii);
        problem = null;
        return true;
    }

    /// <summary>For values read back from the database (already normalized); throws on a value <see cref="TryParse"/> refuses.</summary>
    public static Hostname Parse(string value) =>
        TryParse(value, out var host, out var problem) ? host : throw new ArgumentException($"Hostname {problem}.", nameof(value));

    private static bool Fail(string message, out string? problem)
    {
        problem = message;
        return false;
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex Label();
}

namespace TimeOps.Sources;

/// <summary>Validation of caller input that reaches git arguments or paths.</summary>
internal static class SourceInput
{
    public const int RevisionMaxLength = 255;
    public const int SubPathMaxLength = 500;
    public const int ShaLength = 40;
    public const int Sha256Length = 64;
    private const char Separator = '/';
    private const char Dash = '-';
    private const string Parent = "..";
    private const string Current = ".";
    private static readonly char[] RevisionForbidden = ['~', '^', ':', '\\', '?', '*', '[', ' '];

    public static void ValidateRevision(string revision)
    {
        if (string.IsNullOrEmpty(revision) || revision.Length > RevisionMaxLength || revision[0] == Dash
            || revision.Contains(Parent, StringComparison.Ordinal) || revision.IndexOfAny(RevisionForbidden) >= 0
            || revision.Any(char.IsControl) || revision.Any(char.IsWhiteSpace))
            throw new SourceException(SourceErrorKind.InvalidInput, "The revision is not a valid branch, tag or commit.");
    }

    /// <summary>Null for the whole repository; otherwise a relative, '/'-separated path without '.' or '..' segments.</summary>
    public static string? NormalizeSubPath(string? subPath)
    {
        if (string.IsNullOrEmpty(subPath)) return null;
        var trimmed = subPath.TrimEnd(Separator);
        if (trimmed.Length == 0 || subPath.Length > SubPathMaxLength || trimmed[0] == Separator || trimmed[0] == Dash
            || trimmed.Contains('\\') || trimmed.Any(char.IsControl)
            || trimmed.Split(Separator).Any(s => s.Length == 0 || s == Current || s == Parent))
            throw new SourceException(SourceErrorKind.InvalidInput, "The source path must be a relative path inside the repository.");
        return trimmed;
    }

    public static bool IsFullSha(string value) =>
        value.Length is ShaLength or Sha256Length && value.All(char.IsAsciiHexDigitLower);
}

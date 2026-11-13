namespace TimeOps.Sources;

/// <summary>Configuration section <c>Sources</c>; the host binds it and calls <see cref="Validate"/> on start.</summary>
public sealed class SourcesOptions
{
    public const string Section = "Sources";
    public const string DefaultGitPath = "git";
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 900;
    public const string SchemeHttps = "https";
    public const string SchemeHttp = "http";
    public const string SchemeFile = "file";

    private const long MiB = 1024L * 1024;
    private const long GiB = 1024L * MiB;

    /// <summary>Schemes a host may allow; <c>http</c> and <c>file</c> only for tests or an explicit opt-in.</summary>
    public static readonly IReadOnlyList<string> KnownSchemes = [SchemeHttps, SchemeHttp, SchemeFile];

    /// <summary>The git binary; a bare name is looked up on PATH. Never downloaded automatically.</summary>
    public string GitPath { get; set; } = DefaultGitPath;

    /// <summary>Root of the cache (<c>repos/</c>) and of snapshots (<c>work/</c>); created with mode 0700.</summary>
    public string CacheDirectory { get; set; } = "";

    /// <summary>Limit for one git command.</summary>
    public int CommandTimeoutSeconds { get; set; } = 120;

    public IReadOnlyList<string> AllowedSchemes { get; set; } = [SchemeHttps];

    public int MaxFiles { get; set; } = 20_000;
    public long MaxFileBytes { get; set; } = 50 * MiB;
    public long MaxSnapshotBytes { get; set; } = 256 * MiB;

    /// <summary>A work directory older than this is deleted by prune even when its owner reports itself active.</summary>
    public int MaxWorkAgeHours { get; set; } = 24;

    public int CacheMaxAgeDays { get; set; } = 7;
    public long CacheMaxBytes { get; set; } = 5 * GiB;

    /// <summary>The first problem, or null when the options are usable.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(GitPath)) return "Sources:GitPath is required.";
        if (string.IsNullOrWhiteSpace(CacheDirectory)) return "Sources:CacheDirectory is required.";
        if (CommandTimeoutSeconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
            return $"Sources:CommandTimeoutSeconds must be between {MinTimeoutSeconds} and {MaxTimeoutSeconds}.";
        if (AllowedSchemes.Count == 0 || AllowedSchemes.Any(s => !KnownSchemes.Contains(s, StringComparer.Ordinal)))
            return $"Sources:AllowedSchemes must be a non-empty subset of {string.Join(", ", KnownSchemes)}.";
        if (MaxFiles <= 0 || MaxFileBytes <= 0 || MaxSnapshotBytes <= 0) return "Sources snapshot limits must be positive.";
        if (MaxWorkAgeHours <= 0 || CacheMaxAgeDays <= 0 || CacheMaxBytes <= 0) return "Sources cache limits must be positive.";
        return null;
    }
}

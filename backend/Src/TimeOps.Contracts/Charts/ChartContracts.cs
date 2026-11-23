namespace TimeOps.Contracts.Charts;

/// <summary>
/// A Helm repository offered on the Charts page: a built-in suggestion and/or one that applications of the workspace
/// already install from (<see cref="AppCount"/> &gt; 0). Nothing is saved: the page reads repositories by URL.
/// </summary>
public sealed record ChartRepositoryOption(string Url, string? Name, bool Suggested, int AppCount);

public sealed record ChartRepositoriesResponse(IReadOnlyList<ChartRepositoryOption> Repositories);

/// <summary>A chart of a repository with its newest stable version (newest of all when only pre-releases exist).</summary>
public sealed record ChartSummary(
    string Name,
    string? Description,
    string? Icon,
    string LatestVersion,
    string? LatestAppVersion,
    bool Deprecated,
    int VersionCount);

/// <summary>Every chart of a repository's <c>index.yaml</c>, sorted by name. <see cref="FetchedAt"/>: when TimeOps last read it (UTC).</summary>
public sealed record ChartListResponse(string RepoUrl, DateTime FetchedAt, IReadOnlyList<ChartSummary> Charts);

public sealed record ChartMaintainerResponse(string Name, string? Email, string? Url);

public sealed record ChartVersionOption(string Version, string? AppVersion, string? Created, bool Prerelease, bool Deprecated);

/// <summary>
/// One version of a chart: its metadata from <c>index.yaml</c>, every version for the picker (newest first), and the
/// chart's own README and default values from its archive (null when it has none; cut at 512 KiB, flagged).
/// </summary>
public sealed record ChartDetailResponse(
    string RepoUrl,
    string Name,
    string Version,
    string? AppVersion,
    string? Description,
    string? Home,
    string? Icon,
    string? KubeVersion,
    string? Created,
    bool Deprecated,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<ChartMaintainerResponse> Maintainers,
    IReadOnlyList<ChartVersionOption> Versions,
    string? Readme,
    bool ReadmeTruncated,
    string? Values,
    bool ValuesTruncated);

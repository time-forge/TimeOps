using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Charts;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Charts;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Charts;

namespace TimeOps.Infra.Services.Charts;

/// <summary>
/// Reads public Helm repositories for the Charts page. Indexes are served from the cache for <see cref="IndexFreshFor"/>,
/// then revalidated with their ETag (a 304 keeps the parsed index); archives' README / values are kept for
/// <see cref="FilesFreshFor"/>. Nothing is stored in the database.
/// </summary>
public sealed class ChartService(
    IWorkspaceRepository workspaces,
    IAppRepository apps,
    IChartRepositoryReader reader,
    IChartIndexCache cache,
    TimeProvider time) : IChartService
{
    public static readonly TimeSpan IndexFreshFor = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan FilesFreshFor = TimeSpan.FromMinutes(30);

    public async Task<Result<ChartRepositoriesResponse>> ListRepositoriesAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var used = (await apps.ListHelmRepoUrlsAsync(workspaceId, ct))
            .GroupBy(Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var suggested = ChartSuggestions.All.ToDictionary(s => Key(s.Url), StringComparer.Ordinal);

        var options = used.Select(u => new ChartRepositoryOption(u.Key, suggested.GetValueOrDefault(u.Key)?.Name, suggested.ContainsKey(u.Key), u.Value))
            .OrderByDescending(o => o.AppCount).ThenBy(o => o.Url, StringComparer.Ordinal)
            .Concat(ChartSuggestions.All.Where(s => !used.ContainsKey(Key(s.Url))).Select(s => new ChartRepositoryOption(Key(s.Url), s.Name, true, 0)))
            .ToList();
        return new ChartRepositoriesResponse(options);
    }

    public async Task<Result<ChartListResponse>> ListChartsAsync(Guid workspaceId, string repoUrl, bool refresh, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        if (!ChartRepositoryUrls.TryParse(repoUrl, out var repository)) return ChartErrors.RepoUrlInvalid;
        var index = await LoadIndexAsync(repository, refresh, ct);
        if (index.IsFailed) return index.ToResult();

        return new ChartListResponse(ChartRepositoryUrls.Normalize(repository), index.Value.FetchedAt,
            index.Value.Charts.Select(c =>
            {
                var latest = c.Latest;
                return new ChartSummary(c.Name, latest.Description, latest.Icon, latest.Version, latest.AppVersion, latest.Deprecated, c.Versions.Count);
            }).ToList());
    }

    public async Task<Result<ChartDetailResponse>> GetChartAsync(Guid workspaceId, string repoUrl, string name, string? version, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        if (!ChartRepositoryUrls.TryParse(repoUrl, out var repository)) return ChartErrors.RepoUrlInvalid;
        var index = await LoadIndexAsync(repository, refresh: false, ct);
        if (index.IsFailed) return index.ToResult();

        var chart = index.Value.Charts.FirstOrDefault(c => c.Name == name);
        if (chart is null) return ChartErrors.ChartNotFound(name);
        var picked = string.IsNullOrWhiteSpace(version) ? chart.Latest : chart.Versions.FirstOrDefault(v => v.Version == version.Trim());
        if (picked is null) return ChartErrors.VersionNotFound(name, version!.Trim());

        var archive = picked.Urls.Select(u => ChartRepositoryUrls.Archive(repository, u)).FirstOrDefault(u => u is not null);
        var files = new ChartFiles(null, false, null, false);
        if (archive is not null)
        {
            var read = await LoadFilesAsync(archive, ct);
            if (read.IsFailed) return read.ToResult();
            files = read.Value;
        }

        return new ChartDetailResponse(ChartRepositoryUrls.Normalize(repository), chart.Name, picked.Version, picked.AppVersion, picked.Description,
            picked.Home, picked.Icon, picked.KubeVersion, picked.Created, picked.Deprecated, picked.Sources, picked.Keywords,
            picked.Maintainers.Select(m => new ChartMaintainerResponse(m.Name, m.Email, m.Url)).ToList(),
            chart.Versions.Select(v => new ChartVersionOption(v.Version, v.AppVersion, v.Created, v.Prerelease, v.Deprecated)).ToList(),
            files.Readme, files.ReadmeTruncated, files.Values, files.ValuesTruncated);
    }

    private async Task<Result<CachedChartIndex>> LoadIndexAsync(Uri repository, bool refresh, CancellationToken ct)
    {
        var key = ChartRepositoryUrls.Normalize(repository);
        var now = time.GetUtcNow().UtcDateTime;
        var cached = cache.GetIndex(key);
        if (cached is not null && !refresh && now - cached.CheckedAt < IndexFreshFor) return cached;

        try
        {
            var read = await reader.ReadIndexAsync(repository, cached?.ETag, ct);
            var index = read.NotModified && cached is not null
                ? cached with { CheckedAt = now }
                : new CachedChartIndex(read.Charts, read.ETag, now, now);
            cache.SetIndex(key, index);
            return index;
        }
        catch (ChartRepositoryException error)
        {
            return Map(error);
        }
    }

    private async Task<Result<ChartFiles>> LoadFilesAsync(Uri archive, CancellationToken ct)
    {
        var key = archive.AbsoluteUri;
        var now = time.GetUtcNow().UtcDateTime;
        if (cache.GetFiles(key) is { } cached && now - cached.ReadAt < FilesFreshFor) return cached.Files;
        try
        {
            var files = await reader.ReadFilesAsync(archive, ct);
            cache.SetFiles(key, files, now);
            return files;
        }
        catch (ChartRepositoryException error)
        {
            return Map(error);
        }
    }

    private static AppError Map(ChartRepositoryException error) => error.Failure switch
    {
        ChartRepositoryFailure.NotFound => ChartErrors.RepoNotFound(error.Message),
        ChartRepositoryFailure.TooLarge => ChartErrors.RepoTooLarge(error.Message),
        ChartRepositoryFailure.Invalid => ChartErrors.RepoInvalid(error.Message),
        _ => ChartErrors.RepoUnreachable(error.Message),
    };

    /// <summary>Same form for an application's URL and a suggestion (trailing slash dropped); unparsable URLs stay as typed.</summary>
    private static string Key(string url) => ChartRepositoryUrls.TryParse(url, out var uri) ? ChartRepositoryUrls.Normalize(uri) : url.Trim();
}

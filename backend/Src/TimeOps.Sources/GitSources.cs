using System.Globalization;
using TimeOps.Sources.Cache;
using TimeOps.Sources.Git;
using TimeOps.Sources.Snapshots;

namespace TimeOps.Sources;

/// <summary>The Git implementation of the source engine (git CLI, bare-repository cache, <c>git archive</c> snapshots).</summary>
public sealed class GitSources : ISourceFetcher, ISourceCache
{
    private const string LsRemote = "ls-remote";
    private const string Symref = "--symref";
    private const string NotFoundFormat = "Revision '{0}' was not found in the repository{1}.";
    private const string ShortShaHint = " (commits need the full 40-character SHA)";
    private const int ShortShaMinLength = 4;
    private const string GitDir = "--git-dir";
    private const string CatFile = "cat-file";
    private const string Exists = "-e";
    private const string Archive = "archive";
    private const string TarFormat = "--format=tar";
    private const string EndOfOptions = "--";
    private const string Log = "log";
    private const string One = "-1";
    private const string CommitFormat = "--format=%an%x00%cI%x00%s";
    private const string PathNotFoundFormat = "Path '{0}' does not exist in this commit.";
    private const string ReservedOptionsMessage = "Submodules, LFS and history depth are not supported yet.";
    private const string WorkDirExistsMessage = "This owner already has a snapshot; dispose it first.";

    /// <summary>A checkout waits for another one's fetch + extract of the same repository: two commands' worth.</summary>
    private const int LockWaitCommands = 2;

    private readonly SourcesOptions _options;
    private readonly TimeProvider _time;
    private readonly GitRunner _git;
    private readonly RepositoryCache _cache;
    private readonly SnapshotExtractor _extractor;
    private readonly CachePruner _pruner;

    public GitSources(SourcesOptions options, TimeProvider time)
    {
        var problem = options.Validate();
        if (problem is not null) throw new ArgumentException(problem, nameof(options));
        _options = options;
        _time = time;
        _git = new GitRunner(options);
        _cache = new RepositoryCache(options, _git, time);
        _extractor = new SnapshotExtractor(options);
        _pruner = new CachePruner(options, _git, time);
    }

    public async Task<ResolvedRevision> ResolveAsync(SourceLocation source, SourceCredentials credentials, string revision, CancellationToken ct)
    {
        PlatformGuard.EnsureSupported();
        SourceInput.ValidateRevision(revision);
        var lower = revision.ToLowerInvariant();
        if (SourceInput.IsFullSha(lower)) return new ResolvedRevision(lower, null);

        await _git.EnsureVersionAsync(ct);
        var output = await _git.RunAsync([LsRemote, Symref, source.Url], new GitCall(null, source, credentials), ct);
        return LsRemoteParser.Match(output, revision)
            ?? throw new SourceException(SourceErrorKind.RevisionNotFound, string.Format(CultureInfo.InvariantCulture,
                NotFoundFormat, revision, LooksLikeShortSha(lower) ? ShortShaHint : ""));
    }

    public async Task<SourceSnapshot> CheckoutAsync(SourceLocation source, SourceCredentials credentials, ResolvedRevision revision,
        CheckoutOptions options, WorkOwner owner, CancellationToken ct)
    {
        PlatformGuard.EnsureSupported();
        if (options.Submodules || options.Lfs || options.HistoryDepth is not null)
            throw new SourceException(SourceErrorKind.NotSupported, ReservedOptionsMessage);
        var subPath = SourceInput.NormalizeSubPath(options.SubPath);
        var sha = ResolvedRevision.FromRecorded(revision.Sha.ToLowerInvariant(), revision.Ref).Sha;
        await _git.EnsureVersionAsync(ct);

        var workDir = CacheLayout.WorkDir(_options, owner);
        if (Directory.Exists(workDir)) throw new SourceException(SourceErrorKind.InvalidInput, WorkDirExistsMessage);
        CacheLayout.EnsurePrivateDirectory(_options, workDir);
        try
        {
            await OwnerFile.WriteAsync(workDir, owner, _time.GetUtcNow().UtcDateTime, ct);
            var srcRoot = Directory.CreateDirectory(Path.Combine(workDir, CacheLayout.Src)).FullName;
            var rootPath = subPath is null ? srcRoot : Path.Combine(srcRoot, subPath);
            var local = new GitCall(null, null, SourceCredentials.None);

            await using var held = await RepositoryLock.AcquireAsync(CacheLayout.LockFile(_options, source.CacheKey),
                TimeSpan.FromSeconds(_options.CommandTimeoutSeconds * LockWaitCommands), ct);
            var repoDir = await _cache.EnsureCommitAsync(source, credentials, revision with { Sha = sha }, ct);
            if (subPath is not null && !await _git.TryRunAsync([GitDir, repoDir, CatFile, Exists, $"{sha}:{subPath}"], local, ct))
                throw new SourceException(SourceErrorKind.PathNotFound, string.Format(CultureInfo.InvariantCulture, PathNotFoundFormat, subPath));

            List<string> archive = [GitDir, repoDir, Archive, TarFormat, sha];
            if (subPath is not null) archive.AddRange([EndOfOptions, subPath]);
            var (files, bytes) = (0, 0L);
            await _git.RunPipedAsync(archive, local, async (stream, token) =>
                (files, bytes) = await _extractor.ExtractAsync(stream, srcRoot, rootPath, token), ct);
            var commit = ParseCommit(sha, await _git.RunAsync([GitDir, repoDir, Log, One, CommitFormat, sha], local, ct));
            Directory.CreateDirectory(rootPath);
            return new SourceSnapshot(workDir, rootPath, commit, files, bytes);
        }
        catch
        {
            if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true);
            throw;
        }
    }

    public Task<PruneResult> PruneAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, CancellationToken ct)
    {
        PlatformGuard.EnsureSupported();
        return _pruner.PruneAsync(isOwnerActive, ct);
    }

    public Task RemoveAsync(SourceLocation source, CancellationToken ct)
    {
        PlatformGuard.EnsureSupported();
        return _pruner.RemoveAsync(source.CacheKey, ct);
    }

    public Task RemoveScopeAsync(string cacheScope, CancellationToken ct)
    {
        PlatformGuard.EnsureSupported();
        return _pruner.RemoveScopeAsync(cacheScope, ct);
    }

    private static SourceCommit ParseCommit(string sha, string output)
    {
        var parts = output.TrimEnd('\n').Split('\0');
        var committedAt = parts.Length > 1 && DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var at)
            ? DateTime.SpecifyKind(at, DateTimeKind.Utc)
            : DateTime.MinValue;
        var subject = parts.Length > 2 ? parts[2] : "";
        if (subject.Length > SourceCommit.SubjectMaxLength) subject = subject[..SourceCommit.SubjectMaxLength];
        return new SourceCommit(sha, parts[0], committedAt, subject);
    }

    private static bool LooksLikeShortSha(string value) =>
        value.Length is >= ShortShaMinLength and < SourceInput.ShaLength && value.All(char.IsAsciiHexDigitLower);
}

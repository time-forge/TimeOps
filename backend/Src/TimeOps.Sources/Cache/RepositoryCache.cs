using TimeOps.Sources.Git;

namespace TimeOps.Sources.Cache;

/// <summary>
/// One bare repository per (scope, URL). Fetching a commit takes two steps, like Argo CD's repo-server: the SHA with
/// depth 1 (any mainstream host serves it), else every branch and tag once. Commits used are kept by a
/// <c>refs/timeops/&lt;sha&gt;</c> ref so <c>git gc</c> never drops them. The caller holds the entry's lock.
/// </summary>
internal sealed class RepositoryCache(SourcesOptions options, GitRunner git, TimeProvider time)
{
    private const string GitDir = "--git-dir";
    private const string Init = "init";
    private const string Bare = "--bare";
    private const string Quiet = "-q";
    private const string RevParse = "rev-parse";
    private const string IsBare = "--is-bare-repository";
    private const string True = "true";
    private const string CatFile = "cat-file";
    private const string Exists = "-e";
    private const string CommitSuffix = "^{commit}";
    private const string Fetch = "fetch";
    private const string Depth = "--depth";
    private const string One = "1";
    private const string NoTags = "--no-tags";
    private const string Unshallow = "--unshallow";
    private const string ShallowFile = "shallow";
    private const string HeadsRefspec = "+refs/heads/*:refs/remotes/origin/*";
    private const string TagsRefspec = "+refs/tags/*:refs/tags/*";
    private const string UpdateRef = "update-ref";
    private const string KeepRefPrefix = "refs/timeops/";
    private const string StaleLockPattern = "*.lock";
    private const string NotFoundFormat = "Commit {0} was not found in the repository.";

    private static readonly string[] CorruptionMarkers = ["corrupt", "bad object", "loose object", "not a git repository", "unable to read"];

    /// <summary>Makes sure the commit is in the cache; returns the bare repository's directory.</summary>
    public async Task<string> EnsureCommitAsync(SourceLocation source, SourceCredentials credentials, ResolvedRevision revision, CancellationToken ct)
    {
        var repoDir = CacheLayout.RepoDir(options, source.CacheKey);
        try
        {
            await EnsureCommitOnceAsync(repoDir, source, credentials, revision, ct);
        }
        catch (SourceException error) when (IsCorruption(error))
        {
            // A broken entry is disposable: drop it and fetch once more.
            Directory.Delete(repoDir, recursive: true);
            await EnsureCommitOnceAsync(repoDir, source, credentials, revision, ct);
        }

        var previous = CacheEntryInfo.TryRead(repoDir);
        new CacheEntryInfo(source.NormalizedUrl, source.CacheScope, time.GetUtcNow().UtcDateTime, previous?.LastGcAt).Write(repoDir);
        return repoDir;
    }

    private async Task EnsureCommitOnceAsync(string repoDir, SourceLocation source, SourceCredentials credentials, ResolvedRevision revision, CancellationToken ct)
    {
        await EnsureRepositoryAsync(repoDir, ct);
        var local = new GitCall(null, null, SourceCredentials.None);
        var remote = new GitCall(null, source, credentials);
        if (await HasCommitAsync(repoDir, revision.Sha, ct)) return;

        try
        {
            await git.RunAsync([GitDir, repoDir, Fetch, Quiet, Depth, One, NoTags, source.Url, $"{revision.Sha}:{KeepRefPrefix}{revision.Sha}"], remote, ct);
        }
        catch (SourceException error) when (error.Kind is SourceErrorKind.Failed or SourceErrorKind.RepositoryNotFound && !IsCorruption(error))
        {
            // The server refuses fetching by SHA (or the SHA is unknown): fetch every branch and tag once.
            List<string> args = [GitDir, repoDir, Fetch, Quiet, NoTags];
            if (File.Exists(Path.Combine(repoDir, ShallowFile))) args.Add(Unshallow);
            args.AddRange([source.Url, HeadsRefspec, TagsRefspec]);
            await git.RunAsync(args, remote, ct);
            if (!await HasCommitAsync(repoDir, revision.Sha, ct))
                throw new SourceException(SourceErrorKind.RevisionNotFound, string.Format(System.Globalization.CultureInfo.InvariantCulture, NotFoundFormat, revision.Sha));
            await git.RunAsync([GitDir, repoDir, UpdateRef, KeepRefPrefix + revision.Sha, revision.Sha], local, ct);
        }
    }

    private async Task EnsureRepositoryAsync(string repoDir, CancellationToken ct)
    {
        var local = new GitCall(null, null, SourceCredentials.None);
        if (Directory.Exists(repoDir))
        {
            // A git process killed mid-fetch (cancel, timeout) leaves *.lock files; we hold the entry's exclusive lock,
            // so any left now is stale and would make every later fetch fail.
            foreach (var stale in Directory.EnumerateFiles(repoDir, StaleLockPattern, SearchOption.AllDirectories)) File.Delete(stale);
            var isBare = await git.RunAsync([GitDir, repoDir, RevParse, IsBare], local, ct);
            if (isBare.Trim() == True) return;
            Directory.Delete(repoDir, recursive: true);
        }
        CacheLayout.EnsurePrivateDirectory(options, repoDir);
        await git.RunAsync([Init, Quiet, Bare, repoDir], local, ct);
    }

    private Task<bool> HasCommitAsync(string repoDir, string sha, CancellationToken ct) =>
        git.TryRunAsync([GitDir, repoDir, CatFile, Exists, sha + CommitSuffix], new GitCall(null, null, SourceCredentials.None), ct);

    private static bool IsCorruption(SourceException error) =>
        error.Kind is SourceErrorKind.Failed or SourceErrorKind.RepositoryNotFound
        && CorruptionMarkers.Any(m => error.Message.Contains(m, StringComparison.OrdinalIgnoreCase))
        && !error.Message.Contains("://", StringComparison.Ordinal);
}

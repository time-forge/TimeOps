using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Builds;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.SourceRepositories;
using TimeOps.Sources;

namespace TimeOps.Infra.Builds;

/// <summary>
/// <see cref="IBuildSources"/>: a repository through the source engine (resolve, check out a snapshot owned by the build,
/// <see cref="BuildSourceOwners.Build"/>), or a directory inside one of <see cref="BuildsOptions.PathRoots"/> (symbolic links
/// resolved before the check, read in place, never deleted).
/// </summary>
public sealed class BuildSources(
    ISourceRepositoryRepository repositories,
    ICredentialRepository credentials,
    ISourceFetcher fetcher,
    ISecretProtector secrets,
    IOptions<SourcesOptions> sourcesOptions,
    IOptions<BuildsOptions> buildsOptions,
    ILogger<BuildSources> logger) : IBuildSources
{
    private const string RepositoryGone = "The repository no longer exists.";
    private const string CredentialGone = "The repository's credential was deleted. Choose another one on the repository.";
    private const string CredentialUnreadable =
        "The repository's credential could not be decrypted (the encryption keys of this installation changed). Set it again in Credentials.";
    private const string AuthenticationHint = "Check the repository's credential. ";
    private const string PathNotAllowed = "The directory does not exist or is outside the allowed build roots.";
    private const string RepositoryLineFormat = "Repository {0} ({1})";
    private const string RevisionLineFormat = "Revision {0} → {1}";
    private const string RevisionRefLineFormat = "Revision {0} → {1} ({2})";
    private const string CommitLineFormat = "Commit {0} by {1}: {2} ({3} files)";
    private const string DirectoryLineFormat = "Directory {0}";
    private const int ShortSha = 12;

    public async Task<BuildSourceInfo?> FindAsync(Guid workspaceId, BuildSource source, CancellationToken ct)
    {
        switch (source)
        {
            case BuildSource.Repository repository:
                return await repositories.FindAsync(workspaceId, repository.RepositoryId, ct) is { } found ? new BuildSourceInfo(found.Name) : null;
            case BuildSource.Path path:
                return AllowedDirectory(path.Directory) is { } directory ? new BuildSourceInfo(Path.GetFileName(directory)) : null;
            default:
                throw new ArgumentOutOfRangeException(nameof(source), source.GetType().Name, null);
        }
    }

    public Task<IBuildCheckout> CheckoutAsync(Guid workspaceId, BuildSource source, Guid buildId, Action<string> onLine, CancellationToken ct) =>
        source switch
        {
            BuildSource.Repository repository => CheckoutRepositoryAsync(workspaceId, repository, buildId, onLine, ct),
            BuildSource.Path path => Task.FromResult(CheckoutPath(path, onLine)),
            _ => throw new ArgumentOutOfRangeException(nameof(source), source.GetType().Name, null),
        };

    private IBuildCheckout CheckoutPath(BuildSource.Path path, Action<string> onLine)
    {
        var directory = AllowedDirectory(path.Directory) ?? throw new BuildSourceException(PathNotAllowed);
        onLine(Format(DirectoryLineFormat, directory));
        return new PathCheckout(directory);
    }

    /// <summary>The repository and what signs in to it; throws when either is gone or unreadable.</summary>
    private async Task<(SourceRepository Repository, SourceCredentials Credentials)> RepositoryAsync(Guid workspaceId, Guid repositoryId,
        CancellationToken ct)
    {
        var repository = await repositories.FindAsync(workspaceId, repositoryId, ct) ?? throw new BuildSourceException(RepositoryGone);
        var gitCredentials = SourceCredentials.None;
        if (repository.CredentialId is { } credentialId)
        {
            var credential = await credentials.FindAsync(workspaceId, credentialId, ct) ?? throw new BuildSourceException(CredentialGone);
            try
            {
                gitCredentials = GitCredentials.From(credential, secrets);
            }
            catch (Exception error) when (error is CryptographicException or FormatException)
            {
                throw new BuildSourceException(CredentialUnreadable, error);
            }
        }
        return (repository, gitCredentials);
    }

    public async Task<string> ResolveAsync(Guid workspaceId, BuildSource.Repository source, CancellationToken ct)
    {
        var (repository, gitCredentials) = await RepositoryAsync(workspaceId, source.RepositoryId, ct);
        try
        {
            var location = SourceLocation.Parse(repository.Url, workspaceId.ToString(), sourcesOptions.Value);
            return (await fetcher.ResolveAsync(location, gitCredentials, source.Revision, ct)).Sha;
        }
        catch (SourceException error)
        {
            throw Failure(error);
        }
    }

    private static BuildSourceException Failure(SourceException error) =>
        new(error.Kind == SourceErrorKind.AuthenticationFailed ? AuthenticationHint + error.Message : error.Message, error);

    private async Task<IBuildCheckout> CheckoutRepositoryAsync(Guid workspaceId, BuildSource.Repository source, Guid buildId, Action<string> onLine,
        CancellationToken ct)
    {
        var (repository, gitCredentials) = await RepositoryAsync(workspaceId, source.RepositoryId, ct);
        onLine(Format(RepositoryLineFormat, repository.Name, repository.NormalizedUrl));

        SourceSnapshot? snapshot = null;
        try
        {
            var location = SourceLocation.Parse(repository.Url, workspaceId.ToString(), sourcesOptions.Value);
            var resolved = await fetcher.ResolveAsync(location, gitCredentials, source.Revision, ct);
            onLine(resolved.Ref is null
                ? Format(RevisionLineFormat, source.Revision, Short(resolved.Sha))
                : Format(RevisionRefLineFormat, source.Revision, Short(resolved.Sha), resolved.Ref));
            snapshot = await fetcher.CheckoutAsync(location, gitCredentials, resolved, new CheckoutOptions(), new WorkOwner(BuildSourceOwners.Build, buildId), ct);
            var commit = snapshot.Commit;
            onLine(Format(CommitLineFormat, Short(commit.Sha), commit.Author, commit.Subject, snapshot.FileCount));
            return new SnapshotCheckout(snapshot, logger);
        }
        catch (SourceException error)
        {
            await new SnapshotCheckout(snapshot, logger).DisposeAsync();
            throw Failure(error);
        }
        catch
        {
            await new SnapshotCheckout(snapshot, logger).DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// The directory with every symbolic link resolved, when it exists and lies inside an allowed root (the root itself, or
    /// below it); otherwise null. Resolving first stops a link inside a root from pointing out of it.
    /// </summary>
    internal string? AllowedDirectory(string requested)
    {
        if (!Path.IsPathFullyQualified(requested)) return null;
        string real;
        try
        {
            real = RealPath(requested);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        if (!Directory.Exists(real)) return null;
        foreach (var configured in buildsOptions.Value.PathRoots)
        {
            string root;
            try
            {
                root = RealPath(configured);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (real == root || real.StartsWith(prefix, StringComparison.Ordinal)) return real;
        }
        return null;
    }

    /// <summary>Full path with each existing component's symbolic link followed (to its final target), like <c>realpath</c>.</summary>
    internal static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var next = Path.Combine(current, parts[i]);
            var info = new FileInfo(next);
            if (info.Exists || Directory.Exists(next))
            {
                FileSystemInfo entry = Directory.Exists(next) ? new DirectoryInfo(next) : info;
                if (entry.LinkTarget is not null && entry.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                {
                    // The target may itself sit below other links: resolve it again from the top.
                    next = RealPath(target.FullName);
                }
            }
            current = next;
        }
        return current;
    }

    private static string Short(string sha) => sha.Length > ShortSha ? sha[..ShortSha] : sha;

    private static string Format(string format, params object[] values) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values);

    private sealed class PathCheckout(string directory) : IBuildCheckout
    {
        public string Directory { get; } = directory;

        public string? CommitSha => null;

        // Read in place: the user's directory is never deleted.
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Deletes the snapshot; a failure is logged, never thrown (the cache worker removes what is left).</summary>
    private sealed class SnapshotCheckout(SourceSnapshot? snapshot, ILogger logger) : IBuildCheckout
    {
        public string Directory => snapshot!.RootPath;

        public string? CommitSha => snapshot!.Commit.Sha;

        public async ValueTask DisposeAsync()
        {
            if (snapshot is null) return;
            try
            {
                await snapshot.DisposeAsync();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(error, "Deleting the build snapshot {Directory} failed", snapshot.WorkDirectory);
            }
        }
    }
}

using TimeOps.Builds;

namespace TimeOps.Application.Features.Builds;

// The only ways the Builds feature reaches the rest of TimeOps (spec 2026-12-12-builds-design "What through ports means").
// Infra implements them with the existing features; if Builds moves to an application of its own, these become HTTP
// clients and nothing else in the feature changes. Never inject another feature's repository or service into Builds.

/// <summary>Where a build's code comes from.</summary>
public abstract record BuildSource
{
    private BuildSource()
    {
    }

    /// <summary>A connected repository at <paramref name="Revision"/> (branch, tag, SHA, or <c>HEAD</c>).</summary>
    public sealed record Repository(Guid RepositoryId, string Revision) : BuildSource;

    /// <summary>A directory on the TimeOps machine (later a mounted volume); allowed only inside a configured root.</summary>
    public sealed record Path(string Directory) : BuildSource;
}

/// <summary>What the start of a build shows and stores about its source.</summary>
/// <param name="Name">Repository name, or the directory's own name.</param>
public sealed record BuildSourceInfo(string Name);

/// <summary>The code of one build on disk; disposing removes what the checkout created (never a path source's directory).</summary>
public interface IBuildCheckout : IAsyncDisposable
{
    /// <summary>The source root (the build's context path is relative to it).</summary>
    string Directory { get; }

    /// <summary>The commit (repository sources); null for a path.</summary>
    string? CommitSha { get; }
}

/// <summary>"Give me the code."</summary>
public interface IBuildSources
{
    /// <summary>Null when the source does not exist or is not allowed (a path outside every root).</summary>
    Task<BuildSourceInfo?> FindAsync(Guid workspaceId, BuildSource source, CancellationToken ct);

    /// <summary>
    /// The commit a repository source means now, without checking it out (a pipeline fixes its commits before the first
    /// build). Throws <see cref="BuildSourceException"/> with a user-facing message when it cannot.
    /// </summary>
    Task<string> ResolveAsync(Guid workspaceId, BuildSource.Repository source, CancellationToken ct);

    /// <summary>
    /// Fetches the source for build <paramref name="buildId"/>; progress lines go to <paramref name="onLine"/>.
    /// Throws <see cref="BuildSourceException"/> with a user-facing message (no secret) when it cannot.
    /// </summary>
    Task<IBuildCheckout> CheckoutAsync(Guid workspaceId, BuildSource source, Guid buildId, Action<string> onLine, CancellationToken ct);
}

/// <summary>A source could not be fetched (repository gone, login failed, path not allowed). The message is shown as is.</summary>
public sealed class BuildSourceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What the start of a build shows and stores about its host.</summary>
public sealed record BuildHostInfo(string Name);

/// <summary>An open connection to a build host; disposing closes it.</summary>
public interface IBuildHostSession : IAsyncDisposable
{
    /// <summary>For the progress line, e.g. "web-1 (10.0.0.5) as deploy".</summary>
    string Description { get; }

    IBuildShell Shell { get; }
}

/// <summary>"Give me a machine to build on."</summary>
public interface IBuildHosts
{
    Task<BuildHostInfo?> FindAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Throws <see cref="BuildHostException"/> with a user-facing message when the host cannot be reached.</summary>
    Task<IBuildHostSession> OpenAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}

/// <summary>A build host could not be reached. The message names the server, never a secret.</summary>
public sealed class BuildHostException(string message, Exception? inner = null) : Exception(message, inner);

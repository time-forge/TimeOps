namespace TimeOps.Builds;

/// <summary>
/// A finished build: <see cref="ImageId"/> (<c>sha256:…</c>, the config digest), <see cref="Digest"/> (the manifest digest,
/// set when pushed) and <see cref="ContextBytes"/> (uncompressed size of the sent context).
/// </summary>
public sealed record BuildResult(string ImageId, string? Digest, TimeSpan Duration, long ContextBytes);

/// <summary>One line of the build log, already masked.</summary>
public sealed record BuildLogLine(string Text, bool IsError);

/// <summary>What the host offers: Docker server version, buildx version, and whether docker is reached through sudo.</summary>
public sealed record BuilderVersions(string DockerVersion, string BuildxVersion, bool Sudo);

public enum BuildFailure
{
    InvalidRequest,
    ContextTooLarge,
    DockerMissing,
    NoDaemonAccess,
    BuildxMissing,

    /// <summary>The build itself failed (Dockerfile step, pull, push); the message is the last error line.</summary>
    Failed,
    TimedOut,
}

/// <summary>Every failure of the engine except cancellation (an <see cref="OperationCanceledException"/>). Messages are masked.</summary>
public sealed class BuildException(BuildFailure failure, string message) : Exception(message)
{
    public BuildFailure Failure { get; } = failure;
}

/// <summary>Which images <see cref="ImageBuilder.ListImagesAsync"/> returns: tagged images of <see cref="Repository"/> (a name without tag) carrying every <see cref="LabelFilters"/> entry (<c>key</c> or <c>key=value</c>).</summary>
public sealed record ImageQuery(string Repository, IReadOnlyList<string> LabelFilters);

/// <summary>A tagged image of the host: <see cref="Reference"/> is <c>name:tag</c>; <see cref="CreatedAt"/> UTC.</summary>
public sealed record HostImageRef(string Reference, DateTime CreatedAt);

/// <summary>What <see cref="ImageBuilder.RemoveImagesAsync"/> did with one reference: removed, or kept with docker's reason (in use).</summary>
public sealed record ImageRemovalResult(string Reference, bool Removed, string? Reason);

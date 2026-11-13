namespace TimeOps.Sources;

public enum SourceErrorKind
{
    InvalidInput,
    GitMissing,
    AuthenticationFailed,
    RepositoryNotFound,
    RevisionNotFound,
    AmbiguousRevision,
    PathNotFound,
    Unreachable,
    TimedOut,
    LimitExceeded,
    UnsafeContent,
    NotSupported,
    Failed,
}

/// <summary>A source operation failed. The message never contains credentials; callers map <see cref="Kind"/> to their errors.</summary>
public sealed class SourceException(SourceErrorKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public SourceErrorKind Kind { get; } = kind;
}

namespace TimeOps.Sources;

/// <summary>Resolves revisions and extracts snapshots of a source repository. Failures are <see cref="SourceException"/>.</summary>
public interface ISourceFetcher
{
    /// <summary>Revision (branch, tag, <c>HEAD</c>, full ref, full SHA) → commit SHA. A full SHA needs no network.</summary>
    Task<ResolvedRevision> ResolveAsync(SourceLocation source, SourceCredentials credentials, string revision, CancellationToken ct);

    /// <summary>
    /// Fetches the commit into the cache when missing and extracts it into a new work directory owned by
    /// <paramref name="owner"/>. Dispose the snapshot to delete it.
    /// </summary>
    Task<SourceSnapshot> CheckoutAsync(SourceLocation source, SourceCredentials credentials, ResolvedRevision revision,
        CheckoutOptions options, WorkOwner owner, CancellationToken ct);
}

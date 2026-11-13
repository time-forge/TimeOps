namespace TimeOps.Sources;

/// <summary>An exact commit. <see cref="Ref"/> is informational (history shows the branch / tag); fetching uses the SHA.</summary>
public sealed record ResolvedRevision(string Sha, string? Ref)
{
    public const string RefsPrefix = "refs/";

    /// <summary>Rebuilds what a run recorded, so "Run again" checks out the same commit.</summary>
    public static ResolvedRevision FromRecorded(string sha, string? @ref)
    {
        if (!SourceInput.IsFullSha(sha)) throw new SourceException(SourceErrorKind.InvalidInput, "A full commit SHA is required.");
        if (@ref is not null)
        {
            SourceInput.ValidateRevision(@ref);
            if (!@ref.StartsWith(RefsPrefix, StringComparison.Ordinal))
                throw new SourceException(SourceErrorKind.InvalidInput, "A recorded ref must start with refs/.");
        }
        return new ResolvedRevision(sha, @ref);
    }
}

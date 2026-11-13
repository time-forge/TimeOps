namespace TimeOps.Sources;

/// <summary>The commit a snapshot was taken from.</summary>
public sealed record SourceCommit(string Sha, string Author, DateTime CommittedAt, string Subject)
{
    public const int SubjectMaxLength = 200;
}

/// <summary>
/// A read-only extract of one commit (no <c>.git</c>), owned by one caller. <see cref="DisposeAsync"/> deletes it;
/// a process that dies first leaves it for prune.
/// </summary>
public sealed class SourceSnapshot : IAsyncDisposable
{
    internal SourceSnapshot(string workDirectory, string rootPath, SourceCommit commit, int fileCount, long totalBytes)
    {
        WorkDirectory = workDirectory;
        RootPath = rootPath;
        Commit = commit;
        FileCount = fileCount;
        TotalBytes = totalBytes;
    }

    /// <summary><c>work/&lt;kind&gt;-&lt;id&gt;</c>: everything the snapshot owns.</summary>
    public string WorkDirectory { get; }

    /// <summary>The extracted sub-path (or the repository root).</summary>
    public string RootPath { get; }

    public SourceCommit Commit { get; }
    public int FileCount { get; }
    public long TotalBytes { get; }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(WorkDirectory)) Directory.Delete(WorkDirectory, recursive: true);
        return ValueTask.CompletedTask;
    }
}

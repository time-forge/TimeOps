namespace TimeOps.Provisioning.Ssh;

public enum SftpEntryKind
{
    File,
    Directory,
    Symlink,

    /// <summary>Socket, pipe or device: listed, never opened.</summary>
    Other,
}

/// <summary>
/// One entry of a directory on a server. A symbolic link is described itself (<see cref="SftpEntryKind.Symlink"/>), not
/// what it points to. <paramref name="Permissions"/> is the <c>ls -l</c> form without the type (<c>rw-r--r--</c>).
/// </summary>
public sealed record SftpEntry(string Name, string Path, SftpEntryKind Kind, long Size, DateTime ModifiedAt, string Permissions,
    int UserId, int GroupId);

/// <param name="Path">The directory's real path (absolute, links resolved).</param>
/// <param name="Truncated">The directory holds more entries than the caller asked for.</param>
public sealed record SftpListing(string Path, IReadOnlyList<SftpEntry> Entries, bool Truncated);

/// <summary>A file opened for reading; <paramref name="Size"/> is its size when it was opened.</summary>
public sealed record SftpFile(string Name, string Path, long Size, Stream Content);

public enum SftpFailure
{
    NotFound,
    PermissionDenied,
    NotADirectory,
    NotAFile,
    AlreadyExists,
    DirectoryNotEmpty,

    /// <summary>The server has no SFTP subsystem (disabled in sshd).</summary>
    Unavailable,

    /// <summary>The server refused without saying why (disk full, read-only file system, quota).</summary>
    Refused,
}

/// <summary>The server answered and refused an SFTP operation. Connection problems are <see cref="SshConnectException"/>.</summary>
public sealed class SftpOperationException(SftpFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public SftpFailure Failure { get; } = failure;
}

/// <summary>
/// An authenticated SFTP session, acting with the login user's rights (no sudo). Owns its SSH connection. Calls may run
/// at the same time. Failures: <see cref="SftpOperationException"/> (refused) or <see cref="SshConnectException"/>
/// (connection lost, timeout); then <see cref="IsConnected"/> tells whether the session can still be used.
/// </summary>
public interface ISftpSession : IAsyncDisposable
{
    bool IsConnected { get; }

    /// <summary>The directory the server starts the login user in.</summary>
    string HomeDirectory { get; }

    /// <summary>Lists a directory (through a link to one too), at most <paramref name="maxEntries"/> entries, in no order.</summary>
    Task<SftpListing> ListAsync(string path, int maxEntries, CancellationToken ct);

    Task CreateDirectoryAsync(string path, CancellationToken ct);

    /// <summary>Renames an entry within its directory (a link itself, not its target); never replaces another one.</summary>
    Task RenameAsync(string path, string newName, CancellationToken ct);

    /// <summary>
    /// Deletes a file, a link (never its target) or a directory. A directory that is not empty needs
    /// <paramref name="recursive"/>; links inside it are removed, not followed.
    /// </summary>
    Task DeleteAsync(string path, bool recursive, CancellationToken ct);

    /// <summary>Opens a regular file (through a link too). The caller disposes the content.</summary>
    Task<SftpFile> OpenReadAsync(string path, CancellationToken ct);

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="name"/> in <paramref name="directory"/> and returns whether it
    /// replaced a file. The content goes to a temporary file next to it first, so a broken upload never leaves half a
    /// file. A replaced file keeps its mode and owner; when the login user may not set them, the complete upload is copied
    /// into the old file instead. The login user must be able to create files in the directory. Exceptions of <paramref name="content"/> itself are not translated.
    /// </summary>
    Task<bool> UploadAsync(string directory, string name, Stream content, bool overwrite, CancellationToken ct);
}

public interface ISftpConnector
{
    /// <summary>Connects and authenticates; any host key but <paramref name="expectedFingerprint"/> is refused.</summary>
    /// <param name="operationTimeout">How long one SFTP request may wait for its answer.</param>
    Task<ISftpSession> ConnectAsync(SshTarget target, string expectedFingerprint, TimeSpan timeout, TimeSpan operationTimeout,
        CancellationToken ct);
}

namespace TimeOps.Contracts.ServerFiles;

/// <summary>What a directory entry is. A link is reported as itself, not as its target.</summary>
public enum ServerFileKind
{
    File,
    Directory,
    Symlink,
    Other,
}

/// <param name="Permissions">As <c>ls -l</c> shows them, without the type: <c>rw-r--r--</c>.</param>
public sealed record ServerFileResponse(string Name, string Path, ServerFileKind Kind, long Size, DateTime ModifiedAt, string Permissions,
    int UserId, int GroupId);

/// <summary>A directory: folders first, then by name.</summary>
/// <param name="Path">The real path (links resolved).</param>
/// <param name="HomePath">Where the login user starts.</param>
/// <param name="Truncated">The directory holds more entries than one listing returns.</param>
/// <param name="MaxUploadBytes">The largest file an upload may have, so the UI refuses a larger one before sending it.</param>
public sealed record ServerDirectoryResponse(string Path, string HomePath, IReadOnlyList<ServerFileResponse> Entries, bool Truncated,
    long MaxUploadBytes);

public sealed record CreateServerDirectoryRequest(string Path);

/// <summary>Renames an entry within its directory.</summary>
public sealed record RenameServerFileRequest(string Path, string NewName);

/// <param name="Recursive">Also delete a directory that is not empty.</param>
public sealed record DeleteServerFileRequest(string Path, bool Recursive);

/// <summary>Query of an upload; the body is the file's bytes.</summary>
/// <param name="Directory">Where the file goes.</param>
/// <param name="Overwrite">Replace a file of that name; else the upload is refused.</param>
public sealed record UploadServerFileRequest(string Directory, string Name, bool Overwrite);

public sealed record UploadServerFileResponse(bool Replaced);

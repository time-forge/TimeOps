using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// <see cref="ISftpSession"/> over SSH.NET's <see cref="SftpClient"/>; owns the client.
/// <para>
/// <b>Never call <c>SftpClient.Delete*</c> or <c>RenameFile</c> with a path the user picked</b>: they resolve links first, so
/// deleting a link deletes the file it points to. Entries are taken from their directory's listing
/// (<see cref="EntryAsync"/>) and act on themselves.
/// </para>
/// </summary>
internal sealed class SshNetSftpSession(SftpClient client, HostKeyInfo hostKey) : ISftpSession
{
    private const char Separator = '/';
    private const string Root = "/";
    private const string Self = ".";
    private const string Parent = "..";
    private const string TemporaryPrefix = ".timeops-upload-";
    private const int PermissionBits = 9;

    /// <summary>rw-------, in the digits <see cref="OctalMode"/> explains.</summary>
    private const short PrivateMode = 600;

    private const string PermissionLetters = "rwxrwxrwx";

    private const string ConnectionLostMessage = "The connection to the server was lost.";
    private const string TimeoutMessage = "The server did not answer in time.";

    public bool IsConnected
    {
        get
        {
            try
            {
                return client.IsConnected;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    public string HomeDirectory { get; } = client.WorkingDirectory;

    public Task<SftpListing> ListAsync(string path, int maxEntries, CancellationToken ct) => Run(async () =>
    {
        var directory = await DirectoryAsync(path, ct);
        var entries = new List<SftpEntry>();
        await foreach (var file in client.ListDirectoryAsync(directory, ct))
        {
            if (file.Name is Self or Parent) continue;
            if (entries.Count == maxEntries) return new SftpListing(directory, entries, Truncated: true);
            entries.Add(ToEntry(directory, file));
        }
        return new SftpListing(directory, entries, Truncated: false);
    }, ct);

    public Task CreateDirectoryAsync(string path, CancellationToken ct) => Run(async () =>
    {
        // The server only answers "failure" for a name in use.
        if (await FindEntryAsync(path, ct) is not null) throw Exists(path);
        await client.CreateDirectoryAsync(path, ct);
        return true;
    }, ct);

    public Task RenameAsync(string path, string newName, CancellationToken ct) => Run(async () =>
    {
        var entry = await EntryAsync(path, ct);
        var target = Join(ParentOf(entry.FullName), newName);
        if (await FindEntryAsync(target, ct) is not null) throw Exists(target);
        // A plain SFTP rename: OpenSSH refuses to replace an entry created in between.
        await Task.Run(() => entry.MoveTo(target), ct);
        return true;
    }, ct);

    public Task DeleteAsync(string path, bool recursive, CancellationToken ct) => Run(async () =>
    {
        var entry = await EntryAsync(path, ct);
        await DeleteAsync(entry, recursive, ct);
        return true;
    }, ct);

    public Task<SftpFile> OpenReadAsync(string path, CancellationToken ct) => Run(async () =>
    {
        var file = await client.GetAsync(path, ct); // resolves links
        if (file.IsDirectory || !file.IsRegularFile) throw new SftpOperationException(SftpFailure.NotAFile, $"'{path}' is not a file.");
        var content = await client.OpenAsync(file.FullName, FileMode.Open, FileAccess.Read, ct);
        return new SftpFile(NameOf(path), file.FullName, file.Length, content);
    }, ct);

    public Task<bool> UploadAsync(string directory, string name, Stream content, bool overwrite, CancellationToken ct) => Run(async () =>
    {
        var parent = await DirectoryAsync(directory, ct);
        var target = Join(parent, name);
        var existing = await FindEntryAsync(target, ct);
        if (existing is null)
        {
            await ReplaceAsync(target, existing: null, content, ct);
            return false;
        }

        if (!overwrite) throw Exists(target);
        // Through a link, the file it points to is replaced and the link stays.
        var file = existing.IsSymbolicLink ? await client.GetAsync(target, ct) : existing;
        if (!file.IsRegularFile) throw new SftpOperationException(SftpFailure.NotAFile, $"'{target}' is not a file, so it cannot be replaced.");
        await ReplaceAsync(file.FullName, file, content, ct);
        return true;
    }, ct);

    /// <summary>
    /// Writes a temporary file in the target's directory, then moves it to <paramref name="target"/> in one step. When the
    /// login user may not give it the owner of the file it replaces, the complete file is copied into the old one instead.
    /// </summary>
    private async Task ReplaceAsync(string target, ISftpFile? existing, Stream content, CancellationToken ct)
    {
        var temporary = Join(ParentOf(target), TemporaryPrefix + Guid.NewGuid().ToString("N"));
        var copying = false;
        try
        {
            var movable = existing is null || await PrepareAsync(temporary, target, existing, ct);
            await client.UploadFileAsync(content, temporary, canOverride: true, uploadProgress: null, ct);
            if (movable)
            {
                // New file: a plain rename, which fails when someone created the name meanwhile. Else: replace atomically.
                await Task.Run(() => client.RenameFile(temporary, target, isPosix: existing is not null), ct);
                return;
            }

            await using (var complete = await client.OpenAsync(temporary, FileMode.Open, FileAccess.Read, ct))
            {
                ct.ThrowIfCancellationRequested();
                // From here the old content is gone: a browser that leaves must not stop it.
                copying = true;
                await client.UploadFileAsync(complete, target, canOverride: true, uploadProgress: null, CancellationToken.None);
            }
            copying = false;
            await RemoveQuietlyAsync(temporary);
        }
        catch
        {
            // Stopped while copying: the temporary file is the only complete one, so it stays.
            if (!copying) await RemoveQuietlyAsync(temporary);
            throw;
        }
    }

    /// <summary>
    /// Creates the temporary file with the owner and mode of the file it will replace, before any content is in it. False
    /// when the login user may not set them: then only they can read it, and <paramref name="target"/> was checked to be
    /// writable.
    /// </summary>
    private async Task<bool> PrepareAsync(string temporary, string target, ISftpFile existing, CancellationToken ct)
    {
        await using (await client.OpenAsync(temporary, FileMode.CreateNew, FileAccess.Write, ct))
        {
        }
        try
        {
            var attributes = await client.GetAttributesAsync(temporary, ct);
            if (attributes.UserId != existing.UserId || attributes.GroupId != existing.GroupId)
            {
                attributes.UserId = existing.UserId;
                attributes.GroupId = existing.GroupId;
                await Task.Run(() => client.SetAttributes(temporary, attributes), ct);
            }
            // After the owner: changing it clears the set-id bits.
            await Task.Run(() => client.ChangePermissions(temporary, OctalMode(existing)), ct);
            return true;
        }
        catch (SftpException)
        {
            await Task.Run(() => client.ChangePermissions(temporary, PrivateMode), ct);
            // Refuse before the upload, not after it. Opening does not truncate.
            await using (await client.OpenAsync(target, FileMode.Open, FileAccess.Write, ct))
            {
            }
            return false;
        }
    }

    /// <summary>Best effort, also after a cancellation; the original error matters, not this one.</summary>
    private async Task RemoveQuietlyAsync(string temporary)
    {
        try
        {
            if (client.IsConnected) await client.DeleteFileAsync(temporary, CancellationToken.None);
        }
        catch (Exception error) when (error is SshException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Never created, or the connection is gone.
        }
    }

    private async Task DeleteAsync(ISftpFile entry, bool recursive, CancellationToken ct)
    {
        if (entry.IsDirectory)
        {
            var children = new List<ISftpFile>();
            await foreach (var child in client.ListDirectoryAsync(entry.FullName, ct))
            {
                if (child.Name is Self or Parent) continue;
                if (!recursive) throw new SftpOperationException(SftpFailure.DirectoryNotEmpty, $"'{entry.FullName}' is not empty.");
                children.Add(child);
            }
            foreach (var child in children) await DeleteAsync(child, recursive, ct);
        }
        await entry.DeleteAsync(ct);
    }

    /// <summary>The real path of a directory.</summary>
    private async Task<string> DirectoryAsync(string path, CancellationToken ct)
    {
        var directory = await client.GetAsync(path, ct);
        return directory.IsDirectory
            ? directory.FullName
            : throw new SftpOperationException(SftpFailure.NotADirectory, $"'{path}' is not a directory.");
    }

    private async Task<ISftpFile> EntryAsync(string path, CancellationToken ct) =>
        await FindEntryAsync(path, ct) ?? throw new SftpOperationException(SftpFailure.NotFound, $"'{path}' does not exist.");

    /// <summary>The entry itself (a link is not resolved), read from its directory; null when missing.</summary>
    private async Task<ISftpFile?> FindEntryAsync(string path, CancellationToken ct)
    {
        var name = NameOf(path);
        var directory = await DirectoryAsync(ParentOf(path), ct);
        await foreach (var file in client.ListDirectoryAsync(directory, ct))
        {
            if (string.Equals(file.Name, name, StringComparison.Ordinal)) return file;
        }
        return null;
    }

    private static SftpOperationException Exists(string path) => new(SftpFailure.AlreadyExists, $"'{path}' already exists.");

    private static string ParentOf(string path) => path.LastIndexOf(Separator) is var at and > 0 ? path[..at] : Root;

    private static string NameOf(string path) => path[(path.LastIndexOf(Separator) + 1)..];

    private static string Join(string directory, string name) => directory == Root ? Root + name : directory + Separator + name;

    private static SftpEntry ToEntry(string directory, ISftpFile file) => new(file.Name, Join(directory, file.Name), KindOf(file), file.Length,
        DateTime.SpecifyKind(file.LastWriteTimeUtc, DateTimeKind.Utc), Permissions(file), file.UserId, file.GroupId);

    private static SftpEntryKind KindOf(ISftpFile file) =>
        file.IsSymbolicLink ? SftpEntryKind.Symlink
        : file.IsDirectory ? SftpEntryKind.Directory
        : file.IsRegularFile ? SftpEntryKind.File
        : SftpEntryKind.Other;

    private static bool[] Bits(ISftpFile f) =>
    [
        f.OwnerCanRead, f.OwnerCanWrite, f.OwnerCanExecute, f.GroupCanRead, f.GroupCanWrite, f.GroupCanExecute,
        f.OthersCanRead, f.OthersCanWrite, f.OthersCanExecute,
    ];

    private static string Permissions(ISftpFile file)
    {
        var bits = Bits(file);
        return string.Create(PermissionBits, bits, (text, on) =>
        {
            for (var i = 0; i < text.Length; i++) text[i] = on[i] ? PermissionLetters[i] : '-';
        });
    }

    /// <summary>SSH.NET takes the mode as decimal digits that read as octal: 644 is <c>rw-r--r--</c>.</summary>
    private static short OctalMode(ISftpFile file)
    {
        var bits = Bits(file);
        int Digit(int at) => (bits[at] ? 4 : 0) + (bits[at + 1] ? 2 : 0) + (bits[at + 2] ? 1 : 0);
        return (short)(Digit(0) * 100 + Digit(3) * 10 + Digit(6));
    }

    /// <summary>Translates SSH.NET's exceptions; anything else (the upload's source stream) passes through.</summary>
    private async Task<T> Run<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        try
        {
            return await operation();
        }
        catch (Exception error) when (ct.IsCancellationRequested && error is SshException or SocketException or ObjectDisposedException)
        {
            ct.ThrowIfCancellationRequested();
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, hostKey, error);
        }
        catch (SftpPathNotFoundException error)
        {
            throw new SftpOperationException(SftpFailure.NotFound, "The file or directory does not exist.", error);
        }
        catch (SftpPermissionDeniedException error)
        {
            throw new SftpOperationException(SftpFailure.PermissionDenied, "Permission denied.", error);
        }
        catch (SftpException error)
        {
            throw new SftpOperationException(SftpFailure.Refused, error.Message, error);
        }
        catch (SshOperationTimeoutException error)
        {
            throw new SshConnectException(SshFailure.Timeout, TimeoutMessage, hostKey, error);
        }
        catch (Exception error) when (error is SshException or SocketException or ObjectDisposedException)
        {
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, hostKey, error);
        }
    }

    public ValueTask DisposeAsync()
    {
        client.Dispose();
        return ValueTask.CompletedTask;
    }
}

using System.Collections.Concurrent;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// SFTP over an in-memory file system per host (no network): enough for the service's rules. How a real server treats links,
/// rights and owners is covered by <c>RealSftpTests</c>. <c>/secret</c> is denied to everyone; hosts <c>nosftp.*</c> have no SFTP.
/// </summary>
public sealed class FakeSftpConnector : ISftpConnector
{
    public const string Home = "/home/deploy";
    public const string Denied = "/secret";
    public const string NoSftpPrefix = "nosftp.";

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte[]?>> _hosts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every session opened, oldest first.</summary>
    public ConcurrentQueue<FakeSftpSession> Sessions { get; } = new();

    /// <summary>Path → content; null = a directory.</summary>
    public ConcurrentDictionary<string, byte[]?> Files(string host) =>
        _hosts.GetOrAdd(host, _ => new(StringComparer.Ordinal) { ["/"] = null, ["/home"] = null, [Home] = null, [Denied] = null });

    public IReadOnlyList<FakeSftpSession> SessionsOf(string host) => Sessions.Where(s => s.Host == host).ToList();

    public Task<ISftpSession> ConnectAsync(SshTarget target, string expectedFingerprint, TimeSpan timeout, TimeSpan operationTimeout,
        CancellationToken ct)
    {
        if (target.Host.StartsWith(NoSftpPrefix, StringComparison.Ordinal))
            throw new SftpOperationException(SftpFailure.Unavailable, "The server does not offer SFTP.");
        if (expectedFingerprint != FakeSshConnector.FingerprintOf(target.Host))
            throw new SshConnectException(SshFailure.HostKeyMismatch, "Mismatch.", new HostKeyInfo("ssh-ed25519", FakeSshConnector.FingerprintOf(target.Host)));
        var session = new FakeSftpSession(target.Host, Files(target.Host));
        Sessions.Enqueue(session);
        return Task.FromResult<ISftpSession>(session);
    }
}

public sealed class FakeSftpSession(string host, ConcurrentDictionary<string, byte[]?> files) : ISftpSession
{
    public string Host { get; } = host;

    public bool Disposed { get; private set; }

    /// <summary>The next operation fails like a dropped connection, while <see cref="IsConnected"/> still says yes.</summary>
    public bool FailNext { get; set; }

    public bool IsConnected => !Disposed;

    public string HomeDirectory => FakeSftpConnector.Home;

    public Task<SftpListing> ListAsync(string path, int maxEntries, CancellationToken ct)
    {
        if (Find(path) is not null) throw new SftpOperationException(SftpFailure.NotADirectory, path);
        var entries = files.Where(f => f.Key != "/" && ParentOf(f.Key) == path)
            .Select(f => new SftpEntry(f.Key[(f.Key.LastIndexOf('/') + 1)..], f.Key, f.Value is null ? SftpEntryKind.Directory : SftpEntryKind.File,
                f.Value?.Length ?? 0, DateTime.UtcNow, "rw-r--r--", 1000, 1000)).ToList();
        return Task.FromResult(new SftpListing(path, entries.Take(maxEntries).ToList(), entries.Count > maxEntries));
    }

    public Task CreateDirectoryAsync(string path, CancellationToken ct)
    {
        Find(ParentOf(path));
        return files.TryAdd(path, null) ? Task.CompletedTask : throw new SftpOperationException(SftpFailure.AlreadyExists, path);
    }

    public Task RenameAsync(string path, string newName, CancellationToken ct)
    {
        var content = Find(path);
        if (!files.TryAdd(ParentOf(path).TrimEnd('/') + "/" + newName, content)) throw new SftpOperationException(SftpFailure.AlreadyExists, path);
        files.TryRemove(path, out _);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string path, bool recursive, CancellationToken ct)
    {
        Find(path);
        var inside = files.Keys.Where(k => k.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
        if (inside.Count > 0 && !recursive) throw new SftpOperationException(SftpFailure.DirectoryNotEmpty, path);
        foreach (var key in inside.Append(path)) files.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<SftpFile> OpenReadAsync(string path, CancellationToken ct)
    {
        var content = Find(path) ?? throw new SftpOperationException(SftpFailure.NotAFile, path);
        return Task.FromResult(new SftpFile(path[(path.LastIndexOf('/') + 1)..], path, content.Length, new MemoryStream(content)));
    }

    public async Task<bool> UploadAsync(string directory, string name, Stream content, bool overwrite, CancellationToken ct)
    {
        Find(directory);
        var path = directory.TrimEnd('/') + "/" + name;
        var exists = files.ContainsKey(path);
        if (exists && !overwrite) throw new SftpOperationException(SftpFailure.AlreadyExists, path);
        var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        files[path] = copy.ToArray();
        return exists;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    private static string ParentOf(string path) => path.LastIndexOf('/') is var at and > 0 ? path[..at] : "/";

    private byte[]? Find(string path)
    {
        if (FailNext)
        {
            FailNext = false;
            throw new SshConnectException(SshFailure.Unreachable, "The connection to the server was lost.");
        }
        if (path.StartsWith(FakeSftpConnector.Denied, StringComparison.Ordinal)) throw new SftpOperationException(SftpFailure.PermissionDenied, path);
        return files.TryGetValue(path, out var content) ? content : throw new SftpOperationException(SftpFailure.NotFound, path);
    }
}

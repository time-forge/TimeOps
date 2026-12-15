using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Abstractions;

/// <summary>
/// Whose session it is. <paramref name="ConnectionVersion"/> changes when the server's host, port, user, credential or host
/// key is edited, <paramref name="CredentialUpdatedAt"/> when the credential itself is (a new password or key in the
/// library), so a session of the old connection or login is never used again.
/// </summary>
public readonly record struct ServerFileSessionKey(Guid UserId, Guid ServerId, Guid ConnectionVersion, DateTime? CredentialUpdatedAt);

/// <summary>
/// SFTP sessions kept between requests (in memory, single Api instance): a speed-up only. A lost one is opened again by
/// the next request.
/// </summary>
public interface IServerFileSessions
{
    /// <summary>The open session of this key, in use until the lease is disposed; null when there is none.</summary>
    IServerFileLease? Find(ServerFileSessionKey key);

    /// <summary>
    /// Keeps a new session and returns it in use. When another request was faster, its session is used and
    /// <paramref name="session"/> is closed. At <paramref name="maxSessions"/> the one unused for longest makes room; null
    /// (and <paramref name="session"/> is closed) when all are in use.
    /// </summary>
    Task<IServerFileLease?> AddAsync(ServerFileSessionKey key, ISftpSession session, int maxSessions);

    /// <summary>Closes the sessions nobody used since <paramref name="cutoff"/>; returns how many.</summary>
    Task<int> CloseIdleAsync(DateTime cutoff);

    /// <summary>A place for one upload or download, given back on dispose; null when <paramref name="max"/> are running.</summary>
    IDisposable? TryBeginTransfer(int max);
}

public interface IServerFileLease : IAsyncDisposable
{
    ISftpSession Session { get; }

    /// <summary>The session failed: nobody gets it again; it is closed when its last user is done.</summary>
    void Discard();
}

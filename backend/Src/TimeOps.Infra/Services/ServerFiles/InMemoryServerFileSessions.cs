using TimeOps.Application.Abstractions;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.ServerFiles;

/// <summary><see cref="IServerFileSessions"/> in memory (singleton). A session is closed only when nobody uses it.</summary>
public sealed class InMemoryServerFileSessions(TimeProvider time) : IServerFileSessions, IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ServerFileSessionKey, Entry> _entries = new();
    private int _transfers;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public IServerFileLease? Find(ServerFileSessionKey key)
    {
        lock (_lock)
        {
            // A lost session stays until AddAsync replaces it or the idle check closes it.
            return _entries.TryGetValue(key, out var entry) && entry.Session.IsConnected ? Use(entry) : null;
        }
    }

    public async Task<IServerFileLease?> AddAsync(ServerFileSessionKey key, ISftpSession session, int maxSessions)
    {
        var close = new List<ISftpSession?>();
        IServerFileLease? lease;
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var existing) && existing.Session.IsConnected)
            {
                close.Add(session);
                lease = Use(existing);
            }
            else
            {
                if (existing is not null) close.Add(Retire(existing));
                var oldest = _entries.Count < maxSessions ? null : _entries.Values.Where(e => e.Users == 0).MinBy(e => e.LastUsedAt);
                if (_entries.Count >= maxSessions && oldest is null)
                {
                    close.Add(session);
                    lease = null;
                }
                else
                {
                    if (oldest is not null) close.Add(Retire(oldest));
                    var entry = new Entry(key, session);
                    _entries.Add(key, entry);
                    lease = Use(entry);
                }
            }
        }
        foreach (var unused in close) if (unused is not null) await unused.DisposeAsync();
        return lease;
    }

    public async Task<int> CloseIdleAsync(DateTime cutoff)
    {
        List<ISftpSession> idle;
        lock (_lock)
        {
            idle = _entries.Values.Where(e => e.Users == 0 && (e.LastUsedAt < cutoff || !e.Session.IsConnected)).ToList()
                .Select(e => Retire(e)!).ToList();
        }
        foreach (var session in idle) await session.DisposeAsync();
        return idle.Count;
    }

    public IDisposable? TryBeginTransfer(int max)
    {
        lock (_lock)
        {
            if (_transfers >= max) return null;
            _transfers++;
            return new Transfer(this);
        }
    }

    public async ValueTask DisposeAsync()
    {
        List<ISftpSession> open;
        lock (_lock)
        {
            open = _entries.Values.Select(e => e.Session).ToList();
            _entries.Clear();
        }
        foreach (var session in open) await session.DisposeAsync();
    }

    /// <summary>Call under the lock.</summary>
    private Lease Use(Entry entry)
    {
        entry.Users++;
        return new Lease(this, entry);
    }

    /// <summary>Call under the lock: forgets the entry and returns the session to close now, or null while it is in use.</summary>
    private ISftpSession? Retire(Entry entry)
    {
        _entries.Remove(entry.Key);
        entry.Retired = true;
        return entry.Users == 0 ? entry.Session : null;
    }

    private void Discard(Entry entry)
    {
        lock (_lock)
        {
            if (!entry.Retired) Retire(entry);
        }
    }

    private async ValueTask ReleaseAsync(Entry entry)
    {
        bool close;
        lock (_lock)
        {
            entry.Users--;
            entry.LastUsedAt = Now;
            close = entry is { Retired: true, Users: 0 };
        }
        if (close) await entry.Session.DisposeAsync();
    }

    private sealed class Entry(ServerFileSessionKey key, ISftpSession session)
    {
        public ServerFileSessionKey Key { get; } = key;

        public ISftpSession Session { get; } = session;

        public int Users { get; set; }

        public DateTime LastUsedAt { get; set; }

        /// <summary>No longer handed out; whoever releases it last closes it.</summary>
        public bool Retired { get; set; }
    }

    private sealed class Lease(InMemoryServerFileSessions owner, Entry entry) : IServerFileLease
    {
        private int _released;

        public ISftpSession Session => entry.Session;

        public void Discard() => owner.Discard(entry);

        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _released, 1) == 1 ? ValueTask.CompletedTask : owner.ReleaseAsync(entry);
    }

    private sealed class Transfer(InMemoryServerFileSessions owner) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 1) return;
            lock (owner._lock) owner._transfers--;
        }
    }
}

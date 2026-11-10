using TimeOps.Application.Abstractions;

namespace TimeOps.Infra.Services.Terminal;

/// <summary><see cref="ITerminalSessions"/> in memory (singleton; single Api instance).</summary>
public sealed class InMemoryTerminalSessions : ITerminalSessions
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, TerminalEntry> _entries = new();

    public bool TryAdd(TerminalEntry entry, int maxPerConnection, int maxTotal)
    {
        lock (_lock)
        {
            if (_entries.Count >= maxTotal) return false;
            if (_entries.Values.Count(e => e.Owner.ConnectionId == entry.Owner.ConnectionId) >= maxPerConnection) return false;
            _entries.Add(entry.Id, entry);
            return true;
        }
    }

    public TerminalEntry? Find(Guid sessionId)
    {
        lock (_lock) return _entries.GetValueOrDefault(sessionId);
    }

    public IReadOnlyList<TerminalEntry> ForConnection(string connectionId) => Where(e => e.Owner.ConnectionId == connectionId);

    public IReadOnlyList<TerminalEntry> ForUser(Guid userId) => Where(e => e.Owner.UserId == userId);

    public IReadOnlyList<TerminalEntry> IdleSince(DateTime cutoff) => Where(e => e.LastInputAt < cutoff);

    public bool Remove(Guid sessionId)
    {
        lock (_lock) return _entries.Remove(sessionId);
    }

    private List<TerminalEntry> Where(Func<TerminalEntry, bool> predicate)
    {
        lock (_lock) return _entries.Values.Where(predicate).ToList();
    }
}

using TimeOps.Application.Features.Terminal;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Abstractions;

/// <summary>Terminal output and close events for the owning connection (SignalR in the Api).</summary>
public interface ITerminalEvents
{
    Task OutputAsync(string connectionId, Guid sessionId, string data);

    Task ClosedAsync(string connectionId, Guid sessionId, string reason);
}

/// <summary>One open terminal: its owner, the PTY session and the cancellation of its output pump.</summary>
public sealed class TerminalEntry(Guid id, TerminalOwner owner, string target, ITerminalSession session, DateTime openedAt)
{
    private long _lastInputTicks = openedAt.Ticks;

    public Guid Id { get; } = id;

    public TerminalOwner Owner { get; } = owner;

    /// <summary>What the shell runs on, for logs (<c>server {id}</c>, <c>pod {ns}/{name} ({container}) in cluster {id}</c>).</summary>
    public string Target { get; } = target;

    public ITerminalSession Session { get; } = session;

    /// <summary>Cancelled when the session is closed from this side (stops the output pump).</summary>
    public CancellationTokenSource Stopping { get; } = new();

    public DateTime LastInputAt => new(Interlocked.Read(ref _lastInputTicks), DateTimeKind.Utc);

    public void Touch(DateTime now) => Interlocked.Exchange(ref _lastInputTicks, now.Ticks);
}

/// <summary>
/// Live terminal sessions of this process (in memory, single Api instance). Holds no rules: the service decides;
/// <see cref="Remove"/> is the single gate that lets exactly one closer dispose a session.
/// </summary>
public interface ITerminalSessions
{
    /// <summary>Adds the entry unless a limit is reached (per connection or in total).</summary>
    bool TryAdd(TerminalEntry entry, int maxPerConnection, int maxTotal);

    TerminalEntry? Find(Guid sessionId);

    IReadOnlyList<TerminalEntry> ForConnection(string connectionId);

    IReadOnlyList<TerminalEntry> ForUser(Guid userId);

    IReadOnlyList<TerminalEntry> IdleSince(DateTime cutoff);

    /// <summary>True for the one caller that removed it.</summary>
    bool Remove(Guid sessionId);
}

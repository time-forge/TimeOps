using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace TimeOps.Mcp.Authentication;

/// <summary>
/// Failed token checks per client in fixed one-minute windows (in memory, per process). A client over
/// <see cref="McpOptions.FailedAuthPerMinute"/> is refused until its window ends. Only failures count.
/// </summary>
public sealed class FailedAuthLimiter(IOptions<McpOptions> options, TimeProvider time)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Above this many tracked clients, ended windows are dropped (bounded memory).</summary>
    private const int PruneAbove = 10_000;

    private readonly ConcurrentDictionary<string, (DateTime Start, int Count)> _windows = new();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Time left until the client may try again; null when it is not blocked.</summary>
    public TimeSpan? BlockedFor(string client)
    {
        if (!_windows.TryGetValue(client, out var window)) return null;
        var left = window.Start + Window - Now;
        return left > TimeSpan.Zero && window.Count >= options.Value.FailedAuthPerMinute ? left : null;
    }

    public void RecordFailure(string client)
    {
        var now = Now;
        _windows.AddOrUpdate(client, _ => (now, 1),
            (_, window) => now - window.Start >= Window ? (now, 1) : (window.Start, window.Count + 1));
        if (_windows.Count > PruneAbove)
            foreach (var (key, window) in _windows)
                if (now - window.Start >= Window) _windows.TryRemove(key, out _);
    }
}

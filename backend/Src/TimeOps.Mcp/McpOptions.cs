namespace TimeOps.Mcp;

/// <summary>
/// The MCP endpoint (<c>Mcp</c> section). Off by default. When on, every request carries a personal access token
/// (<c>Authorization: Bearer tops_…</c>, created in Settings → Access tokens).
/// </summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";
    public const int DefaultFailedAuthPerMinute = 20;
    public const int MinFailedAuthPerMinute = 1;
    public const int MaxFailedAuthPerMinute = 1000;

    public const string InvalidMessage = "Mcp options are invalid: Mcp:FailedAuthPerMinute must be 1–1000.";

    public bool Enabled { get; set; }

    /// <summary>Failed token checks one client IP may make per minute before <c>/mcp</c> answers 429.</summary>
    public int FailedAuthPerMinute { get; set; } = DefaultFailedAuthPerMinute;

    public bool IsValid() => FailedAuthPerMinute is >= MinFailedAuthPerMinute and <= MaxFailedAuthPerMinute;
}

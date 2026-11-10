namespace TimeOps.Application.Features.Terminal;

/// <summary><c>Terminal</c> section; validated on start.</summary>
public sealed class TerminalOptions
{
    public const string SectionName = "Terminal";

    /// <summary>A session without input for this long is closed.</summary>
    public int IdleTimeoutMinutes { get; set; } = 30;

    public int MaxSessionsPerConnection { get; set; } = 4;

    /// <summary>Open sessions in this process (each is one SSH connection).</summary>
    public int MaxSessions { get; set; } = 50;

    /// <summary>How often the idle check runs.</summary>
    public int IdleCheckSeconds { get; set; } = 60;

    public TimeSpan IdleTimeout => TimeSpan.FromMinutes(IdleTimeoutMinutes);

    public TimeSpan IdleCheckInterval => TimeSpan.FromSeconds(IdleCheckSeconds);

    public bool IsValid() =>
        IdleTimeoutMinutes is >= 1 and <= 1440
        && MaxSessionsPerConnection is >= 1 and <= 16
        && MaxSessions is >= 1 and <= 500
        && IdleCheckSeconds is >= 5 and <= 3600;
}

namespace TimeOps.Application.Features.ServerFiles;

/// <summary>Section <c>ServerFiles</c>, validated at startup; read only through <c>ISettingsService.GetServerFiles()</c>.</summary>
public sealed class ServerFilesOptions
{
    public const string Section = "ServerFiles";

    /// <summary>An SFTP session nobody used for this long is closed.</summary>
    public int IdleTimeoutSeconds { get; set; } = 300;

    public int IdleCheckSeconds { get; set; } = 30;

    /// <summary>Open browsing sessions of this process (each is one SSH connection).</summary>
    public int MaxSessions { get; set; } = 50;

    /// <summary>Uploads and downloads at the same time in this process (each is one more SSH connection).</summary>
    public int MaxTransfers { get; set; } = 10;

    public int MaxUploadMegabytes { get; set; } = 2048;

    /// <summary>Entries one directory listing returns.</summary>
    public int MaxEntries { get; set; } = 5000;

    public bool IsValid() =>
        IdleTimeoutSeconds is >= 30 and <= 3600
        && IdleCheckSeconds is >= 5 and <= 600
        && MaxSessions is >= 1 and <= 500
        && MaxTransfers is >= 1 and <= 100
        && MaxUploadMegabytes is >= 1 and <= 102_400
        && MaxEntries is >= 100 and <= 50_000;
}

public sealed record ServerFileSettings(TimeSpan IdleTimeout, TimeSpan IdleCheckInterval, int MaxSessions, int MaxTransfers,
    long MaxUploadBytes, int MaxEntries);

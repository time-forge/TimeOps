namespace TimeOps.Application.Features.Settings;

/// <summary>
/// Sign-in attempts per client address (docs/security.md SEC-21): at most <paramref name="PermitLimit"/> in each
/// <paramref name="Window"/>. Read through <see cref="ISettingsService.GetLoginRateLimit"/>.
/// </summary>
public sealed record LoginRateLimitSettings(int PermitLimit, TimeSpan Window);

/// <summary>appsettings section <c>Auth:LoginRateLimit</c>; without it the defaults below apply.</summary>
public sealed class LoginRateLimitOptions
{
    public const string SectionName = "Auth:LoginRateLimit";

    public const int DefaultPermitLimit = 20;
    public const int DefaultWindowSeconds = 60;

    /// <summary>Not lower: a typing mistake or two must never keep the only admin out.</summary>
    public const int MinPermitLimit = 5;
    public const int MaxPermitLimit = 1000;
    public const int MinWindowSeconds = 10;
    public const int MaxWindowSeconds = 3600;

    public int PermitLimit { get; set; } = DefaultPermitLimit;

    public int WindowSeconds { get; set; } = DefaultWindowSeconds;

    public bool IsValid() =>
        PermitLimit is >= MinPermitLimit and <= MaxPermitLimit
        && WindowSeconds is >= MinWindowSeconds and <= MaxWindowSeconds;
}

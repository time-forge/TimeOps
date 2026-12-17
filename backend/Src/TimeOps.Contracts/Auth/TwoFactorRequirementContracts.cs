namespace TimeOps.Contracts.Auth;

/// <summary>Who must use two-factor authentication (Settings → Security).</summary>
public enum TwoFactorRequirement
{
    /// <summary>Everyone decides for themselves (the default).</summary>
    Nobody,
    SystemAdmins,
    Everyone,
}

/// <param name="ChangeToken">Send it back on save to refuse overwriting a newer change; null when never saved.</param>
public sealed record TwoFactorRequirementResponse(TwoFactorRequirement RequiredFor, Guid? ChangeToken);

/// <param name="ChangeToken">The token read with the setting; null skips the check (the last save wins).</param>
public sealed record UpdateTwoFactorRequirementRequest(TwoFactorRequirement RequiredFor, Guid? ChangeToken = null);

namespace TimeOps.Contracts.Auth;

/// <summary>True while no user exists: the UI shows the first-run setup page.</summary>
public sealed record SetupStatusResponse(bool NeedsSetup);

/// <summary>Creates the first user (role <c>system admin</c>). Only accepted while no user exists.</summary>
public sealed record SetupRequest(string Email, string Password);

/// <summary>
/// Sets a new password for an existing user from the host's command line (<c>reset-password</c>); never an Api request.
/// </summary>
public sealed record ResetPasswordRequest(string Email, string Password);

/// <summary>The signed-in user changes their own password; the current one proves it is them.</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>
/// <see cref="Code"/> (authenticator app) or <see cref="RecoveryCode"/> only for a user with two-factor on, after
/// <c>AUTH_TWO_FACTOR_REQUIRED</c>.
/// </summary>
public sealed record LoginRequest(string Email, string Password, bool RememberMe, string? Code = null, string? RecoveryCode = null);

/// <summary>The signed-in user. <see cref="Roles"/> are installation-wide ("system admin"); roles in a workspace are on the workspace.</summary>
/// <param name="TwoFactorSetupRequired">Two-factor authentication is required for this user and not on: every other request
/// answers 403 <c>AUTH_TWO_FACTOR_SETUP_REQUIRED</c> until they set it up.</param>
public sealed record CurrentUserResponse(
    Guid Id, string Email, IReadOnlyList<string> Roles, DateTime CreatedAt, bool TwoFactorSetupRequired);

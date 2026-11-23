namespace TimeOps.Contracts.Auth;

/// <summary>True while no user exists: the UI shows the first-run setup page.</summary>
public sealed record SetupStatusResponse(bool NeedsSetup);

/// <summary>Creates the first user (role <c>system admin</c>). Only accepted while no user exists.</summary>
public sealed record SetupRequest(string Email, string Password);

/// <summary>
/// Sets a new password for an existing user from the host's command line (<c>reset-password</c>); never an Api request.
/// </summary>
public sealed record ResetPasswordRequest(string Email, string Password);

public sealed record LoginRequest(string Email, string Password, bool RememberMe);

/// <summary>The signed-in user. <see cref="Roles"/> are the fixed role names ("dev", "admin", "system admin", "user").</summary>
public sealed record CurrentUserResponse(Guid Id, string Email, IReadOnlyList<string> Roles, DateTime CreatedAt);

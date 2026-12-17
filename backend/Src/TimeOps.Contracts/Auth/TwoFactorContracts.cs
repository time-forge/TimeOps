namespace TimeOps.Contracts.Auth;

/// <summary>The signed-in user's two-factor authentication.</summary>
/// <param name="Required">Required for this user: they cannot turn it off.</param>
public sealed record TwoFactorStatusResponse(bool Enabled, DateTime? EnabledAt, int RecoveryCodesLeft, bool Required);

/// <summary>
/// Proves it is the user before two-factor changes: the password and, when two-factor is on, a code of the app or one
/// recovery code.
/// </summary>
public sealed record ConfirmTwoFactorRequest(string CurrentPassword, string? Code = null, string? RecoveryCode = null);

/// <summary>The new key, for typing and as the content of the QR code. Returned once; it counts after a first code.</summary>
public sealed record TwoFactorSetupResponse(string Key, string Uri);

/// <summary>The first code of the app that scanned the new key.</summary>
public sealed record EnableTwoFactorRequest(string Code);

/// <summary>New recovery codes, shown once. They replace all earlier ones.</summary>
public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

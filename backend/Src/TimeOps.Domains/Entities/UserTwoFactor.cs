namespace TimeOps.Domains.Entities;

/// <summary>
/// The authenticator app of a <see cref="User"/> (docs/security.md SEC-22). Part of the user: its key is the user's id, and
/// <c>User.TwoFactorEnabled</c> says whether sign-in asks for a code. Keys are ciphertext only.
/// </summary>
public sealed class UserTwoFactor
{
    public const int KeyCiphertextMaxLength = 512;

    /// <summary>A setup that is not confirmed by then starts over.</summary>
    public static readonly TimeSpan SetupLifetime = TimeSpan.FromMinutes(10);

    public UserTwoFactor(Guid userId)
    {
        if (userId == Guid.Empty) throw new ArgumentException("User id is required.", nameof(userId));
        UserId = userId;
    }

    private UserTwoFactor()
    {
    }

    public Guid UserId { get; private set; }

    /// <summary>The confirmed key; null until the first setup is confirmed.</summary>
    public string? KeyCiphertext { get; private set; }

    /// <summary>The 30-second step of the last accepted code: that code and earlier ones no longer work.</summary>
    public long? LastUsedStep { get; private set; }

    public DateTime? EnabledAt { get; private set; }

    /// <summary>The key of a setup waiting for its first code; the confirmed one keeps working meanwhile.</summary>
    public string? PendingKeyCiphertext { get; private set; }

    public DateTime? PendingExpiresAt { get; private set; }

    /// <summary>Starts a setup; an unconfirmed earlier one is dropped.</summary>
    public void BeginSetup(string keyCiphertext, DateTime now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyCiphertext);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keyCiphertext.Length, KeyCiphertextMaxLength, nameof(keyCiphertext));
        PendingKeyCiphertext = keyCiphertext;
        PendingExpiresAt = now + SetupLifetime;
    }

    public bool HasPendingSetup(DateTime now) => PendingKeyCiphertext is not null && now < PendingExpiresAt;

    /// <summary>The pending key becomes the key; <paramref name="step"/> is the step of the code that confirmed it.</summary>
    public void ConfirmSetup(long step, DateTime now)
    {
        if (!HasPendingSetup(now)) throw new InvalidOperationException("No two-factor setup to confirm.");
        KeyCiphertext = PendingKeyCiphertext;
        LastUsedStep = step;
        EnabledAt = now;
        PendingKeyCiphertext = null;
        PendingExpiresAt = null;
    }
}

/// <summary>A recovery code of a <see cref="User"/>; only the SHA-256 of the code is stored.</summary>
public sealed class UserRecoveryCode
{
    /// <summary>SHA-256, lowercase hex.</summary>
    public const int CodeHashLength = 64;

    public UserRecoveryCode(Guid userId, string codeHash)
    {
        if (userId == Guid.Empty) throw new ArgumentException("User id is required.", nameof(userId));
        if (codeHash.Length != CodeHashLength) throw new ArgumentException("Code hash must be a SHA-256 in hex.", nameof(codeHash));
        UserId = userId;
        CodeHash = codeHash;
    }

    private UserRecoveryCode()
    {
    }

    public Guid UserId { get; private set; }

    public string CodeHash { get; private set; } = null!;

    public DateTime? UsedAt { get; private set; }
}

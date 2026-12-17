using Microsoft.AspNetCore.Identity;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A person who signs in. Installation-level (no workspace): users and roles are global (docs/database.md).
/// Derives from Identity's <see cref="IdentityUser{TKey}"/> instead of <c>AggregateRoot</c> (single inheritance); the
/// documented exception in AGENTS.md "Domain conventions". Read and written through <c>UserManager&lt;User&gt;</c>.
/// </summary>
public sealed class User : IdentityUser<Guid>
{
    public const int EmailMaxLength = 256;
    public const int PasswordHashMaxLength = 512;
    public const int StampMaxLength = 64;
    public const int PhoneNumberMaxLength = 32;

    public User(string email, DateTime now)
    {
        var trimmed = email.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmed, nameof(email));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, EmailMaxLength, nameof(email));
        if (now.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Timestamps must be UTC.", nameof(now));

        Id = Guid.CreateVersion7();
        UserName = trimmed;
        Email = trimmed;
        SecurityStamp = Guid.NewGuid().ToString();
        CreatedAt = now;
    }

    private User()
    {
    }

    public DateTime CreatedAt { get; private set; }

    /// <summary>
    /// Locked by a system admin since then, until unlocked: no sign-in, session or access token works. Not Identity's
    /// <c>LockoutEnd</c>, the few minutes after wrong passwords. Written by <c>IUserRepository</c>.
    /// </summary>
    public DateTime? LockedAt { get; private set; }

    public bool IsLocked => LockedAt is not null;

    /// <summary>
    /// Recovery: a new password hash (already validated and hashed by Identity), both locks cleared, two-factor off and a new
    /// security stamp, so existing sessions end at their next stamp validation. Saved with one <c>UserManager.UpdateAsync</c>.
    /// </summary>
    public void ResetPassword(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(passwordHash.Length, PasswordHashMaxLength, nameof(passwordHash));
        PasswordHash = passwordHash;
        AccessFailedCount = 0;
        LockoutEnd = null;
        LockedAt = null;
        SetTwoFactor(false);
    }

    /// <summary>
    /// Whether sign-in asks for a code (the key is in <see cref="UserTwoFactor"/>), with a new security stamp: existing
    /// sessions end. Saved with one <c>UserManager.UpdateAsync</c>.
    /// </summary>
    public void SetTwoFactor(bool enabled)
    {
        TwoFactorEnabled = enabled;
        SecurityStamp = Guid.NewGuid().ToString();
    }
}

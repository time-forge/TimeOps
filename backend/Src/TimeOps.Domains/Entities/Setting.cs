using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// One settings section saved in the database (spec 2026-12-08-settings-table-design): <see cref="Value"/> is the JSON
/// of the section's record. <see cref="WorkspaceId"/> null = an installation-wide section, set = a workspace's. A
/// section without a row uses appsettings, else its defaults. Never holds a secret: a section stores a credential id.
/// </summary>
public sealed class Setting : AggregateRoot
{
    public const int KeyMaxLength = 100;
    public const int ValueMaxLength = 16000;

    public Setting(Guid? workspaceId, string key, string value, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, KeyMaxLength, nameof(key));
        if (workspaceId == Guid.Empty) throw new ArgumentException("Use null for an installation-wide setting.", nameof(workspaceId));
        WorkspaceId = workspaceId;
        Key = key;
        Apply(value);
    }

    private Setting()
    {
    }

    public Guid? WorkspaceId { get; private set; }

    /// <summary>The section (<c>navigation</c>, <c>health_check</c>…); unique per workspace, and once installation-wide.</summary>
    public string Key { get; private set; } = null!;

    /// <summary>JSON of the section's record (camelCase, enums as snake-case strings).</summary>
    public string Value { get; private set; } = null!;

    /// <summary>Concurrency token, new on every save: a save based on an older read is refused.</summary>
    public Guid ChangeToken { get; private set; }

    /// <summary>False when the value is unchanged (nothing to save or audit).</summary>
    public bool SetValue(string value, string actor, DateTime now)
    {
        if (Value == value) return false;
        Apply(value);
        SetUpdatedBy(actor, now);
        return true;
    }

    private void Apply(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, ValueMaxLength, nameof(value));
        Value = value;
        ChangeToken = Guid.NewGuid();
    }
}

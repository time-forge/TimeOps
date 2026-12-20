using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A workspace secret that applications reference as <c>${{ secrets.NAME }}</c>. The value is write-only: stored only as
/// <c>ISecretProtector</c> ciphertext, never returned. <see cref="Version"/> grows with every new value, so runs record
/// which value they applied. Names are canonical UPPER_SNAKE_CASE (normalized before they reach the entity), unique in
/// their <see cref="VariableGroup"/>, and never change.
/// </summary>
public sealed class WorkspaceSecret : AggregateRoot, IGroupedValue
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    /// <summary>Plaintext value limit in UTF-8 bytes.</summary>
    public const int ValueMaxBytes = 32000;
    /// <summary>Ciphertext of the largest value (base64 of the bytes plus the Data Protection header).</summary>
    public const int ValueCiphertextMaxLength = 45000;

    /// <summary>A secret of the workspace's default group.</summary>
    public WorkspaceSecret(Guid workspaceId, string name, string? description, string valueCiphertext, string createdBy, DateTime now)
        : this(workspaceId, workspaceId, name, description, valueCiphertext, createdBy, now)
    {
    }

    public WorkspaceSecret(Guid workspaceId, Guid groupId, string name, string? description, string valueCiphertext, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (groupId == Guid.Empty) throw new ArgumentException("Group id is required.", nameof(groupId));
        GroupId = groupId;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        WorkspaceId = workspaceId;
        Name = name;
        Description = Description_(description);
        ValueCiphertext = Ciphertext(valueCiphertext);
        Version = 1;
    }

    private WorkspaceSecret()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>The <see cref="VariableGroup"/> it belongs to (the default group's id is the workspace id).</summary>
    public Guid GroupId { get; private set; }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    public string ValueCiphertext { get; private set; } = null!;

    /// <summary>1 for the first value, +1 for each new value.</summary>
    public int Version { get; private set; }

    public void SetValue(string valueCiphertext, string actor, DateTime now)
    {
        ValueCiphertext = Ciphertext(valueCiphertext);
        Version++;
        SetUpdatedBy(actor, now);
    }

    public void SetDescription(string? description, string actor, DateTime now)
    {
        Description = Description_(description);
        SetUpdatedBy(actor, now);
    }

    private static string? Description_(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var trimmed = description.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, DescriptionMaxLength, nameof(description));
        return trimmed;
    }

    private static string Ciphertext(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, ValueCiphertextMaxLength, nameof(value));
        return value;
    }
}

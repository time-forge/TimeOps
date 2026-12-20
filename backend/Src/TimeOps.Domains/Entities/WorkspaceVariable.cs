using System.Text;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// Non-secret workspace configuration that applications reference as <c>${{ vars.NAME }}</c>: stored, returned and recorded
/// per run in plain text. It lives in the same <see cref="VariableGroup"/>s as secrets and may share a secret's name. Names are
/// canonical UPPER_SNAKE_CASE (normalized before they reach the entity), unique in their group, and never change.
/// </summary>
public sealed class WorkspaceVariable : AggregateRoot, IGroupedValue
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    /// <summary>Value limit in UTF-8 bytes; never more characters than bytes, so it is the column length too.</summary>
    public const int ValueMaxBytes = 4000;

    public WorkspaceVariable(Guid workspaceId, Guid groupId, string name, string? description, string value, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (groupId == Guid.Empty) throw new ArgumentException("Group id is required.", nameof(groupId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        WorkspaceId = workspaceId;
        GroupId = groupId;
        Name = name;
        Description = Trimmed(description);
        Value = Storable(value);
    }

    private WorkspaceVariable()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>The <see cref="VariableGroup"/> it belongs to (the default group's id is the workspace id).</summary>
    public Guid GroupId { get; private set; }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    /// <summary>Exactly as given: never trimmed.</summary>
    public string Value { get; private set; } = null!;

    /// <summary>
    /// 1 to <see cref="ValueMaxBytes"/> UTF-8 bytes, no unpaired surrogate, no control character but tab and line feed.
    /// </summary>
    public static bool IsStorable(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > ValueMaxBytes) return false;
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i]) && value[i] is not ('\t' or '\n')) return false;
            if (!char.IsSurrogate(value[i])) continue;
            if (i + 1 == value.Length || !char.IsSurrogatePair(value[i], value[i + 1])) return false;
            i++;
        }
        return Encoding.UTF8.GetByteCount(value) <= ValueMaxBytes;
    }

    public void SetValue(string value, string actor, DateTime now)
    {
        Value = Storable(value);
        SetUpdatedBy(actor, now);
    }

    public void SetDescription(string? description, string actor, DateTime now)
    {
        Description = Trimmed(description);
        SetUpdatedBy(actor, now);
    }

    private static string Storable(string value) =>
        IsStorable(value) ? value : throw new ArgumentException("The value is empty, too long or holds a control character.", nameof(value));

    private static string? Trimmed(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var trimmed = description.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, DescriptionMaxLength, nameof(description));
        return trimmed;
    }
}

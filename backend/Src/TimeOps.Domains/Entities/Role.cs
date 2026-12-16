using Microsoft.AspNetCore.Identity;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A role. The system roles (<see cref="Roles.System"/>) are fixed; system admins add others, which are held through
/// <see cref="WorkspaceMember"/> and may do what <see cref="RolePermission"/> grants them.
/// Derives from Identity's <see cref="IdentityRole{TKey}"/> instead of <c>AggregateRoot</c> (single inheritance).
/// </summary>
public sealed class Role : IdentityRole<Guid>
{
    public const int NameMaxLength = 64;

    public Role(string name)
    {
        Id = Guid.CreateVersion7();
        SetName(name);
    }

    private Role()
    {
    }

    /// <summary>Never renamed or deleted. By name: the id of <see cref="Roles.SystemAdmin"/> differs per installation.</summary>
    public bool IsSystem => Roles.System.Contains(Name);

    /// <summary>Whether a workspace member can hold it (<see cref="Roles.All"/> are installation-wide).</summary>
    public bool IsWorkspaceRole => !Roles.All.Contains(Name);

    /// <summary>Holds every permission in code, without rows: nobody can lock the admins out.</summary>
    public bool HoldsEveryPermission => Id == WorkspaceRoles.AdminId || !IsWorkspaceRole;

    public void Rename(string name)
    {
        if (IsSystem) throw new InvalidOperationException($"The system role '{Name}' cannot be renamed.");
        SetName(name);
    }

    /// <summary>What makes a name unique, ignoring case; the same as Identity's normalizer.</summary>
    public static string Normalize(string name) => name.Normalize().ToUpperInvariant();

    private void SetName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        Name = name;
        NormalizedName = Normalize(name);
    }
}

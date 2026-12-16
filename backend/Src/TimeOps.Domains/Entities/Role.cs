using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A role. The system roles (<see cref="Roles.System"/>) are fixed; system admins add others, which are held through
/// <see cref="WorkspaceMember"/> and may do what <see cref="RolePermission"/> grants them. A name never changes: users are
/// given a role by its name.
/// Derives from Identity's <see cref="IdentityRole{TKey}"/> instead of <c>AggregateRoot</c> (single inheritance).
/// </summary>
public sealed partial class Role : IdentityRole<Guid>
{
    public const int NameMaxLength = 64;

    public Role(string name)
    {
        if (!IsValidName(name)) throw new ArgumentException($"'{name}' is not a role name.", nameof(name));

        Id = Guid.CreateVersion7();
        Name = name;
        NormalizedName = Normalize(name);
    }

    private Role()
    {
    }

    /// <summary>Never deleted. By name: the id of <see cref="Roles.SystemAdmin"/> differs per installation.</summary>
    public bool IsSystem => Roles.System.Contains(Name);

    /// <summary>Whether a workspace member can hold it (<see cref="Roles.All"/> are installation-wide).</summary>
    public bool IsWorkspaceRole => !Roles.All.Contains(Name);

    /// <summary>Holds every permission in code, without rows: nobody can lock the admins out.</summary>
    public bool HoldsEveryPermission => Id == WorkspaceRoles.AdminId || !IsWorkspaceRole;

    /// <summary>Letters A to Z, words separated by one space or hyphen: no two names look the same.</summary>
    public static bool IsValidName(string name) => name.Length <= NameMaxLength && NamePattern().IsMatch(name);

    /// <summary>What makes a name unique, ignoring case; the same as Identity's normalizer.</summary>
    public static string Normalize(string name) => name.Normalize().ToUpperInvariant();

    [GeneratedRegex(@"\A[A-Za-z]+(?:[ -][A-Za-z]+)*\z")]
    private static partial Regex NamePattern();
}

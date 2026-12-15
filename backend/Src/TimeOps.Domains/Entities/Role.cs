using Microsoft.AspNetCore.Identity;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A role. The list is fixed: <see cref="Roles"/> (installation-wide, seeded on startup) and <see cref="WorkspaceRoles"/>
/// (held through <see cref="WorkspaceMember"/>, inserted by a migration).
/// Derives from Identity's <see cref="IdentityRole{TKey}"/> instead of <c>AggregateRoot</c> (single inheritance).
/// </summary>
public sealed class Role : IdentityRole<Guid>
{
    public const int NameMaxLength = 64;

    public Role(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));

        Id = Guid.CreateVersion7();
        Name = name;
    }

    private Role()
    {
    }
}

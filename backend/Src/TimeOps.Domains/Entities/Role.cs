using Microsoft.AspNetCore.Identity;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A global role (installation-level). The list is fixed in <see cref="Roles"/> and seeded on startup.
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

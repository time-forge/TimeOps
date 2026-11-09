using System.Text.RegularExpressions;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>The tenant. Every business row belongs to exactly one workspace (docs/database.md).</summary>
public sealed partial class Workspace : AggregateRoot
{
    public const int NameMaxLength = 200;
    public const int SlugMaxLength = 63;
    public const int DescriptionMaxLength = 1000;

    /// <summary>Created on startup when no workspace exists.</summary>
    public const string DefaultName = "Default";

    public const string DefaultSlug = "default";

    /// <summary>Lowercase letters, digits and hyphens; starts with a letter; no trailing hyphen.</summary>
    public const string SlugPattern = "^[a-z](?:[a-z0-9-]*[a-z0-9])?$";

    /// <summary>Separates words in a slug and the uniqueness suffix ("team-2").</summary>
    public const char SlugSeparator = '-';

    public Workspace(string name, string slug, string? description, string? createdBy = null)
        : base(createdBy)
    {
        Apply(name, slug, description);
    }

    private Workspace()
    {
    }

    public string Name { get; private set; } = null!;

    public string Slug { get; private set; } = null!;

    public string? Description { get; private set; }

    public void Update(string name, string slug, string? description, string? updatedBy = null)
    {
        Apply(name, slug, description);
        SetUpdatedBy(updatedBy ?? SystemActor);
    }

    public static bool IsValidSlug(string slug) => slug.Length <= SlugMaxLength && SlugRegex().IsMatch(slug);

    // Last line of defence: handlers validate first and return 400; reaching these guards is a bug.
    private void Apply(string name, string slug, string? description)
    {
        var trimmedName = name.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmedName, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedName.Length, NameMaxLength, nameof(name));

        var normalizedSlug = slug.Trim().ToLowerInvariant();
        if (!IsValidSlug(normalizedSlug))
            throw new ArgumentException($"'{slug}' is not a valid workspace slug.", nameof(slug));

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription is not null)
            ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmedDescription.Length, DescriptionMaxLength, nameof(description));

        Name = trimmedName;
        Slug = normalizedSlug;
        Description = trimmedDescription;
    }

    [GeneratedRegex(SlugPattern)]
    private static partial Regex SlugRegex();
}

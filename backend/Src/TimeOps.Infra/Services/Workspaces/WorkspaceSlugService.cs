using System.Globalization;
using System.Text;
using TimeOps.Domains.Repositories;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Workspaces;

public sealed class WorkspaceSlugService(IWorkspaceRepository workspaces) : IWorkspaceSlugService
{
    private const string Fallback = "workspace";

    public async Task<string> GenerateUniqueAsync(string name, CancellationToken ct)
    {
        var baseSlug = Slugify(name);
        var taken = (await workspaces.ListSlugsLikeAsync(baseSlug, ct)).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(baseSlug)) return baseSlug;

        for (var n = 2; ; n++)
        {
            var suffix = $"{Workspace.SlugSeparator}{n}";
            var candidate = baseSlug[..Math.Min(baseSlug.Length, Workspace.SlugMaxLength - suffix.Length)]
                .TrimEnd(Workspace.SlugSeparator) + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    /// <summary>Lowercase ASCII letters/digits separated by single hyphens, starting with a letter.</summary>
    internal static string Slugify(string name)
    {
        // Strip accents ("Không gian" → "khong gian"); "đ" has no decomposition, so map it explicitly.
        var decomposed = name.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != Workspace.SlugSeparator) builder.Append(Workspace.SlugSeparator);
        }

        var slug = builder.ToString().Trim(Workspace.SlugSeparator);
        if (slug.Length == 0 || !char.IsAsciiLetterLower(slug[0]))
            slug = $"{Fallback}{Workspace.SlugSeparator}{slug}".TrimEnd(Workspace.SlugSeparator);
        slug = slug[..Math.Min(slug.Length, Workspace.SlugMaxLength)].TrimEnd(Workspace.SlugSeparator);
        return slug;
    }
}

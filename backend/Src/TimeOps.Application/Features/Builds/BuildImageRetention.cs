using TimeOps.Builds;

namespace TimeOps.Application.Features.Builds;

/// <summary>Runtime settings of builds (<c>ISettingsService.GetBuilds()</c>). <see cref="ImagesToKeep"/> 0 = never remove.</summary>
public sealed record BuildSettings(int ImagesToKeep);

/// <summary>
/// Which images TimeOps built a host no longer keeps (the one rule): of one image name, only the tags successful builds
/// gave are candidates (a tag a person added, like <c>:prod</c>, never is, even on a built image); of those the
/// <c>keep</c> newest stay, and the image just built always stays. Only images carrying this workspace's build labels are
/// listed, so another workspace's or a hand-built image is never a candidate; an image a container uses is refused by
/// docker itself.
/// </summary>
public static class BuildImageRetention
{
    /// <summary>The label filters that find this workspace's images built by TimeOps.</summary>
    public static IReadOnlyList<string> Filters(Guid workspaceId) =>
        [BuildLabels.Build, BuildLabels.Workspace + "=" + workspaceId.ToString("D", System.Globalization.CultureInfo.InvariantCulture)];

    /// <param name="builtReferences"><c>name:tag</c> of every successful build of this name on the host (the current one need not be in it).</param>
    public static IReadOnlyList<string> ToRemove(IReadOnlyList<HostImageRef> images, IReadOnlySet<string> builtReferences, int keep, string current)
    {
        if (keep <= 0) return [];
        // The build running now is not recorded as succeeded yet: its own image counts as built.
        images = [.. images.Where(i => builtReferences.Contains(i.Reference) || i.Reference == current)];
        var kept = images.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Reference, StringComparer.Ordinal)
            .Take(keep).Select(i => i.Reference).Append(current).ToHashSet(StringComparer.Ordinal);
        return [.. images.Select(i => i.Reference).Distinct(StringComparer.Ordinal).Where(r => !kept.Contains(r))
            .Order(StringComparer.Ordinal)];
    }
}

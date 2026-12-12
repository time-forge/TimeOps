using System.Globalization;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Builds;

/// <summary>
/// The labels TimeOps writes on every image it builds (the one place that names them): which build made it, in which
/// workspace, from which source and commit. They tell TimeOps' images apart from others on a host (later: keep the last
/// N, reuse an image of the same commit). Never a secret or a value of the build: anyone who can inspect the image reads them.
/// </summary>
public static class BuildLabels
{
    public const string Build = "io.timeops.build";
    public const string Workspace = "io.timeops.workspace";
    public const string Source = "io.timeops.source";

    /// <summary>The OCI standard key for the commit the image was built from.</summary>
    public const string Revision = "org.opencontainers.image.revision";

    public static IReadOnlyDictionary<string, string> For(BuildRun run, string? commitSha)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Build] = run.Id.ToString("D", CultureInfo.InvariantCulture),
            [Workspace] = run.WorkspaceId.ToString("D", CultureInfo.InvariantCulture),
        };
        var source = run.SourceKind == BuildSourceKind.Repository ? run.RepositoryName : run.SourcePath;
        if (!string.IsNullOrEmpty(source)) labels[Source] = source;
        if (!string.IsNullOrEmpty(commitSha)) labels[Revision] = commitSha;
        return labels;
    }
}

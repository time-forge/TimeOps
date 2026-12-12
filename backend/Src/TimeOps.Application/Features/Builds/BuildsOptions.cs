namespace TimeOps.Application.Features.Builds;

/// <summary>
/// Section <c>Builds</c>, validated at startup. <see cref="PathRoots"/> is host config (it bounds what users may read on
/// the TimeOps machine, so only whoever runs the host sets it); <see cref="ImagesToKeep"/> is a runtime setting, read only
/// through <c>ISettingsService.GetBuilds()</c>.
/// </summary>
public sealed class BuildsOptions
{
    public const string Section = "Builds";

    /// <summary>
    /// Absolute directories a path build may read from (a build reads every file of its directory). Empty = path builds
    /// refused. Later a mounted volume is listed here.
    /// </summary>
    public List<string> PathRoots { get; set; } = [];

    public const int DefaultImagesToKeep = 3;
    public const int MaxImagesToKeep = 100;

    /// <summary>
    /// Images TimeOps built that each image name keeps on a host (the newest; the one just built always counts); older
    /// ones are removed at the end of every successful build unless a container uses them. 0 = never remove.
    /// </summary>
    public int ImagesToKeep { get; set; } = DefaultImagesToKeep;

    public bool IsValid() => PathRoots.All(r => !string.IsNullOrWhiteSpace(r) && Path.IsPathFullyQualified(r))
                             && ImagesToKeep is >= 0 and <= MaxImagesToKeep;
}

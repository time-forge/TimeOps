namespace TimeOps.Application.Features.Builds;

/// <summary>
/// Host config of the Builds feature (section <c>Builds</c>; not a runtime setting: it bounds what users may read on the
/// TimeOps machine, so only whoever runs the host sets it). Validated at startup.
/// </summary>
public sealed class BuildsOptions
{
    public const string Section = "Builds";

    /// <summary>
    /// Absolute directories a path build may read from (a build reads every file of its directory). Empty = path builds
    /// refused. Later a mounted volume is listed here.
    /// </summary>
    public List<string> PathRoots { get; set; } = [];

    public bool IsValid() => PathRoots.All(r => !string.IsNullOrWhiteSpace(r) && Path.IsPathFullyQualified(r));
}

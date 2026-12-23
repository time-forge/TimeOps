namespace TimeOps.Contracts.Systems;

/// <summary>
/// Facts about the running TimeOps process that every signed-in user may see and that never change while it runs
/// (docs/api/system.md). Grouped by topic, so later facts are added as new groups; facts for system admins only or
/// values that change go to endpoints of their own.
/// </summary>
public sealed record SystemInfoResponse(VersionInfo Version);

/// <param name="Number">The release version (the Git tag without <c>v</c>, e.g. <c>0.1.0-dev.5</c>); <c>0.0.0-dev</c> outside a release.</param>
/// <param name="Commit">The Git commit it was built from; null when the build did not know it.</param>
public sealed record VersionInfo(string Number, string? Commit);

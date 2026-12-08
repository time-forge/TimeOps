namespace TimeOps.Docker;

/// <summary>
/// Docker networks TimeOps creates and owns on every Docker host (spec 2026-12-08-docker-shared-network-design). Every
/// name here is used through these constants; <c>deploy/docker/install.sh</c> repeats them (a test keeps both in step).
/// </summary>
public static class DockerNetworks
{
    /// <summary>
    /// The host's shared network: template databases join it under their application's name (an alias, never the
    /// service name); a user's compose joins it by declaring it <c>external</c>. Created when missing, never removed.
    /// </summary>
    public const string Shared = "timeops-network";

    /// <summary>The label marking a network TimeOps created.</summary>
    public const string OwnerLabel = "io.timeops.owner";

    public const string OwnerValue = "timeops";

    /// <summary>The driver of <see cref="Shared"/>: a single-host network where containers reach each other by name.</summary>
    public const string Driver = "bridge";
}

/// <summary>What <see cref="DockerApiSession.EnsureNetworkAsync"/> did: <see cref="Created"/> is false when the network existed.</summary>
public sealed record NetworkEnsured(bool Created);

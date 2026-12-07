namespace TimeOps.Application.Features.Docker;

/// <summary>
/// TimeOps itself as a system Docker application (<c>DockerAppRole.Instance</c>), so the host's proxy can give it a domain
/// (spec 2026-12-07-instance-domain-design). deploy/docker/install.sh runs the compose project with these names; change
/// them only together with it.
/// </summary>
public static class InstanceDomain
{
    /// <summary>The compose project install.sh starts, and the application's name (reserved for user applications).</summary>
    public const string AppName = "timeops";

    /// <summary>The compose service (and container) of TimeOps.</summary>
    public const string Service = "timeops";

    /// <summary>The port TimeOps listens on inside its container (the base image's default).</summary>
    public const int Port = 8080;

    /// <summary>
    /// The stored compose file of the instance application: it only names the service for the domain checks. TimeOps never
    /// writes it to the host (the application is never applied).
    /// </summary>
    public const string Compose = """
        # TimeOps itself, started by deploy/docker/install.sh (compose project "timeops"). Never applied by TimeOps.
        services:
          timeops:
            image: ghcr.io/time-forge/timeops
        """;
}

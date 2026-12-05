namespace TimeOps.Contracts.Docker;

/// <summary>
/// One container's log on a Docker host (any container of the daemon, by name or id).
/// </summary>
/// <param name="Container">Name or id, as <c>docker</c> accepts it.</param>
/// <param name="TailLines">1–5000; null = 500.</param>
/// <param name="SinceSeconds">Only lines of the last N seconds; null = all kept lines.</param>
/// <param name="Timestamps">Prefix each line with its timestamp.</param>
public sealed record DockerContainerLogRequest(string Container, int? TailLines, int? SinceSeconds, bool? Timestamps);

/// <summary>The log text (stdout and stderr merged as they came); <paramref name="Truncated"/> = longer than 1 MiB, the start was cut.</summary>
public sealed record DockerContainerLogResponse(string Text, bool Truncated);

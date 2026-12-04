namespace TimeOps.Docker;

/// <summary>
/// A session on a Docker host (Infra: the server's SSH session, pinned host key). The engine sends only fixed command
/// lines; every value travels inside the script on stdin (<see cref="DockerScripts"/>).
/// </summary>
public interface IDockerShell
{
    /// <summary>
    /// Runs <paramref name="command"/>, writes <paramref name="stdin"/> to it (then end of input), reports each output line
    /// as it arrives (<c>true</c> = stderr) and returns the exit code.
    /// </summary>
    Task<int> RunAsync(string command, string stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct);
}

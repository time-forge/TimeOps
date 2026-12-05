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

    /// <summary>
    /// Runs a fixed command (<see cref="DockerScripts.DialStdio"/>) and returns its stdin / stdout as a byte stream: the
    /// Docker API relayed by the host's own CLI. Hosts that cannot (test doubles) keep this default.
    /// </summary>
    Task<IDockerStream> OpenStreamAsync(string command, CancellationToken ct) =>
        throw new NotSupportedException("This Docker shell does not open byte streams.");
}

/// <summary>A command's stdin / stdout as raw bytes (<see cref="IDockerShell.OpenStreamAsync"/>).</summary>
public interface IDockerStream : IAsyncDisposable
{
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);

    /// <summary>Reads the next output; 0 once the command ended or the connection closed.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);

    /// <summary>The command's exit status once it ended; null while it runs.</summary>
    int? ExitStatus { get; }
}

namespace TimeOps.Builds;

/// <summary>
/// The host a build runs on. Infra implements it over the server's SSH session (pinned host key); tests run commands in a
/// local <c>sh</c>. The command is always <see cref="BuildScripts.Runner"/>: every value travels on stdin.
/// </summary>
public interface IBuildShell
{
    /// <summary>
    /// Runs <paramref name="command"/>, copies <paramref name="stdin"/> to it (then end of input), reports each output line
    /// as it arrives (<c>true</c> = stderr) and returns the exit code.
    /// <para>On timeout or cancellation the shell must first send <c>TERM</c> to the command (over SSH: a channel
    /// <c>signal</c> request, SSH.NET <c>SshCommand.CancelAsync</c>), give it a few seconds to exit, and only then close the
    /// channel. An exec channel without a PTY gets no signal when it is closed, and docker has already read its whole
    /// stdin, so closing alone would leave the build (and its secret files) running on the host. The script's traps
    /// pass the signal to docker and remove the work directory.</para>
    /// </summary>
    Task<int> RunAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct);
}

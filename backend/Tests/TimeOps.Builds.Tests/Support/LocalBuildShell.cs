using System.Diagnostics;

namespace TimeOps.Builds.Tests.Support;

/// <summary>
/// <see cref="IBuildShell"/> on this machine: the command runs in a local <c>/bin/sh</c> with the given environment, stdin
/// is copied while output is read. A timeout or cancellation does what <see cref="IBuildShell"/> asks of every shell: TERM
/// to the command only (like an SSH <c>signal</c> request; its children get nothing from us), a grace period, then the
/// whole process tree is killed (like closing the channel).
/// </summary>
internal sealed class LocalBuildShell(IReadOnlyDictionary<string, string> environment) : IBuildShell
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);

    public List<string> Commands { get; } = [];

    public async Task<int> RunAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
    {
        Commands.Add(command);
        var start = new ProcessStartInfo("/bin/sh", ["-c", command])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (name, value) in environment) start.Environment[name] = value;

        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, false); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLine(e.Data, true); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var copy = CopyInputAsync(process, stdin, limit.Token);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            await TerminateAsync(process);
            throw;
        }
        await copy;
        process.WaitForExit(); // flush the async readers
        return process.ExitCode;
    }

    /// <summary>The "exited after TERM" flag is what the tests read: the script's traps cleaned up on their own.</summary>
    public bool ExitedAfterTerm { get; private set; }

    private async Task TerminateAsync(Process process)
    {
        using (var kill = Process.Start(new ProcessStartInfo("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)])))
            if (kill is not null) await kill.WaitForExitAsync();
        using var grace = new CancellationTokenSource(Grace);
        try
        {
            await process.WaitForExitAsync(grace.Token);
            ExitedAfterTerm = true;
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    /// <summary>A script that exits before reading all of stdin (an early error) closes the pipe: that is not a failure here.</summary>
    private static async Task CopyInputAsync(Process process, Stream stdin, CancellationToken ct)
    {
        try
        {
            await stdin.CopyToAsync(process.StandardInput.BaseStream, ct);
            process.StandardInput.Close();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }
}

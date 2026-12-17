namespace TimeOps.Api.Commands;

/// <summary>A command of the Api's executable. Returns the process exit code (<see cref="ExitCodes"/>).</summary>
public delegate Task<int> HostCommand(IServiceProvider services, IReadOnlyList<string> args, CommandConsole console, CancellationToken ct);

public static class HostCommands
{
    /// <summary>Null when the first argument is not a command (then it is configuration).</summary>
    public static HostCommand? Find(string name) => name switch
    {
        ResetPasswordCommand.Name => ResetPasswordCommand.RunAsync,
        DisableSecurityRulesCommand.Name => DisableSecurityRulesCommand.RunAsync,
        _ => null,
    };
}

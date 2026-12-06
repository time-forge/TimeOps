namespace TimeOps.Provisioning.Modules;

/// <summary>
/// What a module did. <see cref="Changed"/> is only true after the module re-read the machine and confirmed the change
/// (or, in plan, when it would change). <see cref="WouldRun"/>: plan cannot predict (a command without creates/removes).
/// <see cref="Diff"/> describes the change and never contains secret values or file contents.
/// </summary>
public sealed record ModuleResult(bool Changed, string? Diff = null, string? Output = null, bool WouldRun = false);

/// <summary>The module could not reach the desired state; the message is shown as the step's result.</summary>
public sealed class ModuleFailedException(string message) : Exception(message);

/// <summary>
/// Runs one fixed module script on the machine with the step's become/timeout/masking. <paramref name="env"/> holds the
/// module's values (<c>TIMEOPS_MODULE_*</c>): they reach the script as environment variables, never in its text.
/// </summary>
public interface IModuleShell
{
    Task<(int Exit, string StdOut)> RunAsync(string phase, string script, IReadOnlyDictionary<string, string> env, CancellationToken ct);
}

/// <summary>
/// A configuration-management module (the common name and parameters of the module it mirrors). Agentless: it runs fixed shell
/// scripts and follows five phases — read state, compare, plan returns the diff, apply, re-read and verify.
/// </summary>
public interface IModule
{
    string Name { get; }

    /// <summary>Strict, at profile load time; throws <see cref="Profiles.ProfileFormatException"/> with file and path.</summary>
    object ParseArgs(ModuleArgs args);

    /// <param name="expand">Expands <c>$TIMEOPS_*</c> references in a string argument (engine side, not a shell).</param>
    Task<ModuleResult> ExecuteAsync(object args, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct);
}

/// <summary>A step's module and its parsed arguments.</summary>
public sealed record ModuleCall(IModule Module, object Args);

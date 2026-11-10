namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>shell</c> (Ansible <c>ansible.builtin.shell</c>): runs <c>cmd</c> through <c>sh</c>. <c>creates</c> /
/// <c>removes</c> skip it when the path already exists / no longer exists. <c>cmd</c> is never expanded by the engine:
/// the remote shell reads <c>$TIMEOPS_*</c> from the environment, as in shell steps.
/// </summary>
public sealed class ShellModule : IModule
{
    public const string ModuleName = "shell";
    public const string PathVariable = "TIMEOPS_MODULE_PATH";

    private const string CmdArg = "cmd";
    private const string CreatesArg = "creates";
    private const string RemovesArg = "removes";
    private const string TestScript = "[ -e \"$TIMEOPS_MODULE_PATH\" ]";
    private const string RunDiffFormat = "run: {0}";

    public static class Phases
    {
        public const string Test = "test";
        public const string Run = "run";
    }

    public sealed record Args(string Cmd, string? Creates, string? Removes);

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(CmdArg, CreatesArg, RemovesArg);
        return new Args(args.RequiredString(CmdArg), args.OptionalString(CreatesArg), args.OptionalString(RemovesArg));
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var guard = args.Creates ?? args.Removes;
        if (guard is not null)
        {
            var path = ModulePaths.Absolute(expand(guard), args.Creates is not null ? CreatesArg : RemovesArg);
            var (exit, _) = await shell.RunAsync(Phases.Test, TestScript, new Dictionary<string, string> { [PathVariable] = path }, ct);
            var exists = exit == 0;
            if (args.Creates is not null ? exists : !exists) return new ModuleResult(Changed: false);
        }

        if (checkMode)
            return guard is null
                ? new ModuleResult(Changed: false, WouldRun: true)
                : new ModuleResult(Changed: true, Diff: string.Format(System.Globalization.CultureInfo.InvariantCulture, RunDiffFormat, FirstLine(args.Cmd)));

        var (code, output) = await shell.RunAsync(Phases.Run, args.Cmd, new Dictionary<string, string>(), ct);
        if (code != 0) throw new ModuleFailedException($"`{FirstLine(args.Cmd)}` exited with {code}");
        return new ModuleResult(Changed: true, Output: output);
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();
}

/// <summary>Path checks shared by modules (after expansion, at run time).</summary>
internal static class ModulePaths
{
    public static string Absolute(string path, string argument)
    {
        if (!path.StartsWith('/') || path.Split('/').Contains("..") || path.Contains('\n'))
            throw new ModuleFailedException($"`{argument}` must be an absolute path without '..': '{path}'");
        return path;
    }
}

using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>package</c> (Ansible <c>ansible.builtin.package</c> / <c>apt</c>): <c>name</c> (one or a list), <c>state</c>
/// <c>present | absent</c>, <c>update_cache</c>. Debian/Ubuntu (dpkg + apt-get). Names reach the scripts only through
/// <see cref="NamesVariable"/>, after a strict name check.
/// </summary>
public sealed partial class PackageModule : IModule
{
    public const string ModuleName = "package";
    public const string NamesVariable = "TIMEOPS_MODULE_NAMES";
    public const string StateVariable = "TIMEOPS_MODULE_STATE";
    public const string StatePresent = "present";
    public const string StateAbsent = "absent";

    private const string NameArg = "name";
    private const string StateArg = "state";
    private const string UpdateCacheArg = "update_cache";
    private const string Installed = "installed";
    private const string InstallDiff = "install: ";
    private const string RemoveDiff = "remove: ";
    private const string Separator = ", ";

    private const string ReadScript =
        "for p in $TIMEOPS_MODULE_NAMES; do if dpkg-query -W -f='${db:Status-Status}' \"$p\" 2>/dev/null | grep -qx installed; "
        + "then echo \"$p installed\"; else echo \"$p missing\"; fi; done";
    // Wait for the dpkg lock (unattended-upgrades holds it right after a cloud VM boots) instead of failing at once.
    private const string UpdateScript = "DEBIAN_FRONTEND=noninteractive apt-get -o DPkg::Lock::Timeout=300 update -q";
    // Names are validated against NameRegex, so word splitting of $TIMEOPS_MODULE_NAMES is safe and intended.
    private const string ApplyScript =
        "if [ \"$TIMEOPS_MODULE_STATE\" = absent ]; then DEBIAN_FRONTEND=noninteractive apt-get -o DPkg::Lock::Timeout=300 remove -y -q -- $TIMEOPS_MODULE_NAMES; "
        + "else DEBIAN_FRONTEND=noninteractive apt-get -o DPkg::Lock::Timeout=300 install -y -q -- $TIMEOPS_MODULE_NAMES; fi";

    private static readonly IReadOnlyList<string> States = [StatePresent, StateAbsent];

    public static class Phases
    {
        public const string Read = "read";
        public const string Update = "update";
        public const string Apply = "apply";
    }

    public sealed record Args(IReadOnlyList<string> Names, bool Present, bool UpdateCache);

    [GeneratedRegex("^[a-z0-9][a-z0-9+.-]*$")]
    private static partial Regex NameRegex();

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(NameArg, StateArg, UpdateCacheArg);
        return new Args(args.StringOrList(NameArg), args.OneOf(StateArg, States, StatePresent) == StatePresent,
            args.Bool(UpdateCacheArg, false));
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var names = args.Names.Select(n => expand(n).Trim()).ToList();
        foreach (var name in names)
            if (!NameRegex().IsMatch(name)) throw new ModuleFailedException($"'{name}' is not a valid package name");

        var installed = await InstalledAsync(shell, names, ct);
        var todo = args.Present ? names.Where(n => !installed.Contains(n)).ToList() : names.Where(installed.Contains).ToList();
        if (todo.Count == 0) return new ModuleResult(Changed: false);

        var diff = (args.Present ? InstallDiff : RemoveDiff) + string.Join(Separator, todo);
        if (checkMode) return new ModuleResult(Changed: true, Diff: diff);

        var env = new Dictionary<string, string>
        {
            [NamesVariable] = string.Join(' ', todo),
            [StateVariable] = args.Present ? StatePresent : StateAbsent,
        };
        if (args.UpdateCache) await RequireAsync(shell, Phases.Update, UpdateScript, env, ct);
        await RequireAsync(shell, Phases.Apply, ApplyScript, env, ct);

        var after = await InstalledAsync(shell, names, ct);
        if (args.Present ? !names.All(after.Contains) : names.Any(after.Contains))
            throw new ModuleFailedException($"packages did not reach state {(args.Present ? StatePresent : StateAbsent)}: {diff}");
        return new ModuleResult(Changed: true, Diff: diff);
    }

    private static async Task<HashSet<string>> InstalledAsync(IModuleShell shell, IReadOnlyList<string> names, CancellationToken ct)
    {
        var (exit, output) = await shell.RunAsync(Phases.Read, ReadScript,
            new Dictionary<string, string> { [NamesVariable] = string.Join(' ', names) }, ct);
        if (exit != 0) throw new ModuleFailedException($"reading installed packages exited with {exit}");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' '))
            .Where(parts => parts is [_, Installed])
            .Select(parts => parts[0])
            .ToHashSet(StringComparer.Ordinal);
    }

    private static async Task RequireAsync(IModuleShell shell, string phase, string script, IReadOnlyDictionary<string, string> env,
        CancellationToken ct)
    {
        var (exit, _) = await shell.RunAsync(phase, script, env, ct);
        if (exit != 0) throw new ModuleFailedException($"apt-get {phase} exited with {exit}");
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>ufw</c> (Ansible <c>community.general.ufw</c>): either a rule (<c>rule</c>, <c>port</c>, <c>proto</c>, <c>delete</c>) or the
/// firewall <c>state</c> (<c>enabled | disabled</c>). Rules are read with <c>ufw show added</c> (works while inactive).
/// Without ufw it fails, except in plan (an earlier step may install it); deleting a rule without ufw is a no-op.
/// </summary>
public sealed partial class UfwModule : IModule
{
    public const string ModuleName = "ufw";
    /// <summary>allow | deny | reject | limit, or <see cref="EnableAction"/> / <see cref="DisableAction"/>.</summary>
    public const string RuleVariable = "TIMEOPS_MODULE_RULE";
    /// <summary>port[/proto] for rules.</summary>
    public const string TargetVariable = "TIMEOPS_MODULE_TARGET";
    public const string EnableAction = "enable";
    public const string DisableAction = "disable";
    /// <summary>Set to <see cref="DeleteFlag"/> to remove the rule (<c>ufw delete …</c>).</summary>
    public const string DeleteVariable = "TIMEOPS_MODULE_DELETE";
    public const string DeleteFlag = "1";

    private const string RuleArg = "rule";
    private const string PortArg = "port";
    private const string ProtoArg = "proto";
    private const string StateArg = "state";
    private const string DeleteArg = "delete";
    private const string DeleteDiffFormat = "ufw delete {0} {1}";
    private const string StateEnabled = "enabled";
    private const string StateDisabled = "disabled";
    private const string ProtoAny = "any";
    private const string StatusPrefix = "status=";
    private const string StatusActive = "active";
    private const string StatusMissing = "missing";
    private const string RuleLineFormat = "ufw {0} {1}";
    private const string EnableDiff = "enable firewall";
    private const string DisableDiff = "disable firewall";
    private const string NotInstalled = "ufw is not installed";

    private const string ReadScript =
        "if ! command -v ufw >/dev/null 2>&1; then echo status=missing; exit 0; fi; "
        + "if ufw status | grep -q '^Status: active'; then echo status=active; else echo status=inactive; fi; "
        + "ufw show added | grep '^ufw ' || true";
    private const string ApplyScript =
        "case \"$TIMEOPS_MODULE_RULE\" in enable) ufw --force enable;; disable) ufw disable;; "
        + "*) if [ \"$TIMEOPS_MODULE_DELETE\" = 1 ]; then ufw delete \"$TIMEOPS_MODULE_RULE\" \"$TIMEOPS_MODULE_TARGET\"; "
        + "else ufw \"$TIMEOPS_MODULE_RULE\" \"$TIMEOPS_MODULE_TARGET\"; fi;; esac";

    private static readonly IReadOnlyList<string> Rules = ["allow", "deny", "reject", "limit"];
    private static readonly IReadOnlyList<string> Protos = [ProtoAny, "tcp", "udp"];
    private static readonly IReadOnlyList<string> States = [StateEnabled, StateDisabled];

    public static class Phases
    {
        public const string Read = "read";
        public const string Apply = "apply";
    }

    public sealed record Args(string? Rule, string? Port, string Proto, bool? Enabled, bool Delete = false);

    [GeneratedRegex(@"^(\d{1,5})(?::(\d{1,5}))?$")]
    private static partial Regex PortRegex();

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(RuleArg, PortArg, ProtoArg, StateArg, DeleteArg);
        var isRule = args.Has(RuleArg) || args.Has(PortArg);
        if (isRule == args.Has(StateArg)) throw args.Error(StateArg, "use either rule + port, or state");
        if (!isRule)
        {
            if (args.Has(DeleteArg)) throw args.Error(DeleteArg, "only applies to a rule");
            return new Args(null, null, ProtoAny, args.OneOf(StateArg, States, StateEnabled) == StateEnabled);
        }
        return new Args(args.OneOf(RuleArg, Rules, Rules[0]), args.RequiredString(PortArg), args.OneOf(ProtoArg, Protos, ProtoAny), null,
            args.Bool(DeleteArg, false));
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var (action, target, diff, ruleLine) = args.Enabled is { } enabled
            ? (enabled ? EnableAction : DisableAction, "", enabled ? EnableDiff : DisableDiff, "")
            : RuleChange(args, expand(args.Port!).Trim());

        var before = await ReadAsync(shell, ct);
        if (before.Status == StatusMissing)
        {
            if (args.Delete) return new ModuleResult(Changed: false); // no firewall, no rule to delete
            if (checkMode) return new ModuleResult(Changed: true, Diff: diff);
            throw new ModuleFailedException(NotInstalled);
        }
        if (Satisfied(args, before, ruleLine)) return new ModuleResult(Changed: false);
        if (checkMode) return new ModuleResult(Changed: true, Diff: diff);

        var (exit, _) = await shell.RunAsync(Phases.Apply, ApplyScript,
            new Dictionary<string, string>
            {
                [RuleVariable] = action,
                [TargetVariable] = target,
                [DeleteVariable] = args.Delete ? DeleteFlag : "",
            }, ct);
        if (exit != 0) throw new ModuleFailedException($"`{diff}` exited with {exit}");
        if (!Satisfied(args, await ReadAsync(shell, ct), ruleLine)) throw new ModuleFailedException($"`{diff}` did not take effect");
        return new ModuleResult(Changed: true, Diff: diff);
    }

    /// <summary>The ufw action, its target, the diff shown, and the rule's line in <c>ufw show added</c>.</summary>
    private static (string Action, string Target, string Diff, string RuleLine) RuleChange(Args args, string port)
    {
        var match = PortRegex().Match(port);
        if (!match.Success || !InRange(match.Groups[1].Value) || (match.Groups[2].Success && !InRange(match.Groups[2].Value)))
            throw new ModuleFailedException($"'{port}' is not a port or a port range (1-65535)");
        if (match.Groups[2].Success && args.Proto == ProtoAny) throw new ModuleFailedException("a port range needs proto tcp or udp");
        var target = args.Proto == ProtoAny ? port : $"{port}/{args.Proto}";
        var line = string.Format(CultureInfo.InvariantCulture, RuleLineFormat, args.Rule, target);
        return (args.Rule!, target, args.Delete ? string.Format(CultureInfo.InvariantCulture, DeleteDiffFormat, args.Rule, target) : line, line);
    }

    private static bool InRange(string value) => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 65535;

    private static bool Satisfied(Args args, (string Status, IReadOnlySet<string> Rules) state, string ruleLine) =>
        args.Enabled is { } enabled ? (state.Status == StatusActive) == enabled : state.Rules.Contains(ruleLine) != args.Delete;

    private static async Task<(string Status, IReadOnlySet<string> Rules)> ReadAsync(IModuleShell shell, CancellationToken ct)
    {
        var (exit, output) = await shell.RunAsync(Phases.Read, ReadScript, new Dictionary<string, string>(), ct);
        if (exit != 0) throw new ModuleFailedException($"reading the firewall exited with {exit}");
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var status = lines.FirstOrDefault(l => l.StartsWith(StatusPrefix, StringComparison.Ordinal))?[StatusPrefix.Length..] ?? StatusMissing;
        return (status, lines.Where(l => !l.StartsWith(StatusPrefix, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal));
    }
}

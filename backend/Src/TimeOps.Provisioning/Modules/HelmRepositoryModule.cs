using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>helm_repository</c> (Ansible <c>kubernetes.core.helm_repository</c>): adds or removes a chart repository of the
/// helm CLI (per user: use the same <c>become</c> as the <c>helm</c> steps). Like Ansible, a repository with another
/// URL is an error unless <c>force_update</c> is true. Credentials are not supported yet.
/// </summary>
public sealed partial class HelmRepositoryModule : IModule
{
    public const string ModuleName = "helm_repository";
    public const string NameVariable = "TIMEOPS_MODULE_NAME";
    public const string UrlVariable = "TIMEOPS_MODULE_URL";
    public const string StateVariable = "TIMEOPS_MODULE_STATE";
    public const string ForceVariable = "TIMEOPS_MODULE_FORCE";
    public const string StatePresent = "present";
    public const string StateAbsent = "absent";

    private const string NameArg = "name";
    private const string RepoNameArg = "repo_name";
    private const string UrlArg = "url";
    private const string RepoUrlArg = "repo_url";
    private const string StateArg = "state";
    private const string RepoStateArg = "repo_state";
    private const string ForceUpdateArg = "force_update";
    private const string ForceArg = "force";
    private const string BinaryPathArg = "binary_path";
    private const string True = "true";
    private const string False = "false";

    private const string Prelude =
        "h=$TIMEOPS_MODULE_HELM; command -v \"$h\" >/dev/null 2>&1 || { echo \"helm not found: $h\" >&2; exit 127; }; ";
    /// <summary>Prints the repositories as JSON ("[]" when there are none: helm then exits 1).</summary>
    private const string ReadScript = Prelude
        + "if out=$(\"$h\" repo list -o json 2>&1); then printf '%s\\n' \"$out\"; "
        + "else case \"$out\" in *\"no repositories\"*) echo '[]' ;; *) printf '%s\\n' \"$out\" >&2; exit 1 ;; esac; fi";
    private const string ApplyScript = Prelude
        + "if [ \"$TIMEOPS_MODULE_STATE\" = absent ]; then \"$h\" repo remove \"$TIMEOPS_MODULE_NAME\"; "
        + "elif [ \"$TIMEOPS_MODULE_FORCE\" = true ]; then \"$h\" repo add --force-update \"$TIMEOPS_MODULE_NAME\" \"$TIMEOPS_MODULE_URL\"; "
        + "else \"$h\" repo add \"$TIMEOPS_MODULE_NAME\" \"$TIMEOPS_MODULE_URL\"; fi";

    private static readonly IReadOnlyList<string> States = [StatePresent, StateAbsent];

    public static class Phases
    {
        public const string Read = "read";
        public const string Apply = "apply";
    }

    public sealed record Args(string Name, string? Url, bool Present, bool ForceUpdate, string BinaryPath);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,62}$")]
    private static partial Regex RepoNameRegex();

    [GeneratedRegex("^(https?|oci)://[^\\s]+$")]
    private static partial Regex UrlRegex();

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(NameArg, RepoNameArg, UrlArg, RepoUrlArg, StateArg, RepoStateArg, ForceUpdateArg, ForceArg, BinaryPathArg);
        var name = Pick(args, NameArg, RepoNameArg) ?? throw args.Error(NameArg, "is required");
        var url = Pick(args, UrlArg, RepoUrlArg);
        var present = args.OneOf(Pick(args, StateArg, RepoStateArg) is null ? StateArg : args.Has(RepoStateArg) ? RepoStateArg : StateArg,
            States, StatePresent) == StatePresent;
        if (present && string.IsNullOrWhiteSpace(url)) throw args.Error(UrlArg, "is required when the repository is present");
        if (args.Has(ForceUpdateArg) && args.Has(ForceArg)) throw args.Error(ForceArg, $"cannot be combined with `{ForceUpdateArg}`");
        var force = args.Bool(args.Has(ForceArg) ? ForceArg : ForceUpdateArg, false);
        return new Args(name, url, present, force, args.OptionalString(BinaryPathArg) ?? HelmModule.DefaultBinary);
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var name = expand(args.Name).Trim();
        if (!RepoNameRegex().IsMatch(name)) throw new ModuleFailedException($"'{name}' is not a valid repository name");
        var url = args.Url is null ? "" : expand(args.Url).Trim().TrimEnd('/');
        if (args.Present && !UrlRegex().IsMatch(url)) throw new ModuleFailedException($"'{url}' is not a valid repository URL");
        var binary = expand(args.BinaryPath).Trim();
        if (binary != HelmModule.DefaultBinary) binary = ModulePaths.Absolute(binary, BinaryPathArg);

        var env = new Dictionary<string, string>
        {
            [HelmModule.HelmVariable] = binary,
            [NameVariable] = name,
            [UrlVariable] = url,
            [StateVariable] = args.Present ? StatePresent : StateAbsent,
            [ForceVariable] = args.ForceUpdate ? True : False,
        };

        var current = (await ListAsync(shell, env, ct)).GetValueOrDefault(name);
        string? diff;
        if (!args.Present) diff = current is null ? null : $"remove repo {name}";
        else if (current is null) diff = $"add repo {name} ({url})";
        else if (current.TrimEnd('/') == url) diff = null;
        else if (!args.ForceUpdate)
            throw new ModuleFailedException($"repository {name} already points to {current}; set force_update: true to replace it");
        else diff = $"update repo {name}: {current} → {url}";

        if (diff is null) return new ModuleResult(Changed: false);
        if (checkMode) return new ModuleResult(Changed: true, Diff: diff);

        var (exit, _) = await shell.RunAsync(Phases.Apply, ApplyScript, env, ct);
        if (exit != 0) throw new ModuleFailedException($"helm repo {(args.Present ? "add" : "remove")} exited with {exit}");

        var after = (await ListAsync(shell, env, ct)).GetValueOrDefault(name);
        var reached = args.Present ? after?.TrimEnd('/') == url : after is null;
        if (!reached) throw new ModuleFailedException($"repository did not reach the desired state: {diff}");
        return new ModuleResult(Changed: true, Diff: diff);
    }

    private static async Task<Dictionary<string, string>> ListAsync(IModuleShell shell, IReadOnlyDictionary<string, string> env, CancellationToken ct)
    {
        var (exit, output) = await shell.RunAsync(Phases.Read, ReadScript, env, ct);
        if (exit == HelmModule.HelmMissingExit) throw new ModuleFailedException($"helm is not installed ({env[HelmModule.HelmVariable]}); run the helm-cli profile first");
        if (exit != 0) throw new ModuleFailedException($"helm repo list exited with {exit}");
        try
        {
            return (JsonNode.Parse(output.Trim()) as JsonArray ?? [])
                .Select(repo => ((string?)repo?["name"], (string?)repo?["url"]))
                .Where(repo => repo.Item1 is not null)
                .ToDictionary(repo => repo.Item1!, repo => repo.Item2 ?? "", StringComparer.Ordinal);
        }
        catch (JsonException error)
        {
            throw new ModuleFailedException($"unreadable helm repo list: {error.Message}");
        }
    }

    private static string? Pick(ModuleArgs args, string name, string alias)
    {
        if (args.Has(name) && args.Has(alias)) throw args.Error(alias, $"cannot be combined with `{name}`");
        return args.OptionalString(args.Has(alias) ? alias : name);
    }
}

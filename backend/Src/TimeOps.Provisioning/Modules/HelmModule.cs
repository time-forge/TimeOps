using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TimeOps.Provisioning.Modules;

/// <summary>
/// <c>helm</c> (Ansible <c>kubernetes.core.helm</c>): installs, upgrades or uninstalls one release with the helm CLI on
/// the machine (helm 4, or helm 3 ≥ 3.13 for <c>helm get metadata</c>). Same argument names and aliases as Ansible, a subset of them
/// (unsupported ones are rejected). Like Ansible it reads the release first and changes it only when the chart, its
/// version (when <c>chart_version</c> is set), the user values or the status differ. Values travel base64 in
/// <see cref="ValuesVariable"/> into a private temp file (<c>-f</c>), never on the command line; the diff never shows them.
/// </summary>
public sealed partial class HelmModule : IModule
{
    public const string ModuleName = "helm";
    public const string HelmVariable = "TIMEOPS_MODULE_HELM";
    public const string KubeconfigVariable = "TIMEOPS_MODULE_KUBECONFIG";
    public const string NameVariable = "TIMEOPS_MODULE_NAME";
    public const string NamespaceVariable = "TIMEOPS_MODULE_NAMESPACE";
    public const string ChartVariable = "TIMEOPS_MODULE_CHART";
    public const string RepoUrlVariable = "TIMEOPS_MODULE_REPO_URL";
    public const string VersionVariable = "TIMEOPS_MODULE_VERSION";
    /// <summary>Base64 of the values as JSON (a valid helm values file).</summary>
    public const string ValuesVariable = "TIMEOPS_MODULE_VALUES";
    public const string CreateNamespaceVariable = "TIMEOPS_MODULE_CREATE_NAMESPACE";
    public const string WaitVariable = "TIMEOPS_MODULE_WAIT";
    public const string AtomicVariable = "TIMEOPS_MODULE_ATOMIC";
    public const string TimeoutVariable = "TIMEOPS_MODULE_TIMEOUT";
    public const string UpdateRepoCacheVariable = "TIMEOPS_MODULE_UPDATE_REPO_CACHE";
    public const string PurgeVariable = "TIMEOPS_MODULE_PURGE";
    public const string StatePresent = "present";
    public const string StateAbsent = "absent";
    /// <summary>Exit code of the read script when the helm binary is missing.</summary>
    public const int HelmMissingExit = 127;
    /// <summary>The values' JSON travels in one environment string, which Linux caps at 128 KiB.</summary>
    public const int MaxValuesBytes = 65536;
    public const string DefaultTimeout = "5m0s";
    public const string DefaultBinary = "helm";

    private const string NameArg = "name";
    private const string ReleaseNameArg = "release_name";
    private const string NamespaceArg = "namespace";
    private const string ReleaseNamespaceArg = "release_namespace";
    private const string ChartRefArg = "chart_ref";
    private const string ChartRepoUrlArg = "chart_repo_url";
    private const string ChartVersionArg = "chart_version";
    private const string StateArg = "state";
    private const string ReleaseStateArg = "release_state";
    private const string ValuesArg = "values";
    private const string ReleaseValuesArg = "release_values";
    private const string CreateNamespaceArg = "create_namespace";
    private const string WaitArg = "wait";
    private const string AtomicArg = "atomic";
    private const string TimeoutArg = "timeout";
    private const string UpdateRepoCacheArg = "update_repo_cache";
    private const string PurgeArg = "purge";
    private const string KubeconfigArg = "kubeconfig";
    private const string KubeconfigPathArg = "kubeconfig_path";
    private const string BinaryPathArg = "binary_path";

    private const string Absent = "absent";
    private const string StatusDeployed = "deployed";
    private const string StatusUninstalled = "uninstalled";
    private const string True = "true";
    private const string False = "false";
    private const string Latest = "latest";
    private const string ChangeSeparator = ", ";
    private const string ChartFormat = "chart {0} → {1}";
    private const string VersionFormat = "chart {0} → {1}";
    private const string ValuesChanged = "values changed";
    private const string StatusFormat = "status {0}";

    /// <summary>Exports the helm binary and kubeconfig; every phase starts with it.</summary>
    private const string Prelude =
        "h=$TIMEOPS_MODULE_HELM; if [ -n \"$TIMEOPS_MODULE_KUBECONFIG\" ]; then KUBECONFIG=$TIMEOPS_MODULE_KUBECONFIG; export KUBECONFIG; fi; "
        + "command -v \"$h\" >/dev/null 2>&1 || { echo \"helm not found: $h\" >&2; exit 127; }; ";
    /// <summary>Prints "absent", or the metadata JSON then the user values JSON (one line each).</summary>
    private const string ReadScript = Prelude
        + "if m=$(\"$h\" get metadata \"$TIMEOPS_MODULE_NAME\" -n \"$TIMEOPS_MODULE_NAMESPACE\" -o json 2>&1); then "
        + "v=$(\"$h\" get values \"$TIMEOPS_MODULE_NAME\" -n \"$TIMEOPS_MODULE_NAMESPACE\" -o json) || exit 1; printf '%s\\n%s\\n' \"$m\" \"$v\"; "
        + "else case \"$m\" in *\"not found\"*) echo absent ;; *) printf '%s\\n' \"$m\" >&2; exit 1 ;; esac; fi";
    private const string RepoUpdateScript = Prelude + "\"$h\" repo update";
    private const string ApplyScript = Prelude
        + "umask 077; f=$(mktemp) || exit 1; trap 'rm -f \"$f\"' EXIT; printf '%s' \"$TIMEOPS_MODULE_VALUES\" | base64 -d > \"$f\" || exit 1; "
        + "set -- upgrade --install \"$TIMEOPS_MODULE_NAME\" \"$TIMEOPS_MODULE_CHART\" -n \"$TIMEOPS_MODULE_NAMESPACE\" -f \"$f\" --reset-values --timeout \"$TIMEOPS_MODULE_TIMEOUT\"; "
        + "if [ -n \"$TIMEOPS_MODULE_REPO_URL\" ]; then set -- \"$@\" --repo \"$TIMEOPS_MODULE_REPO_URL\"; fi; "
        + "if [ -n \"$TIMEOPS_MODULE_VERSION\" ]; then set -- \"$@\" --version \"$TIMEOPS_MODULE_VERSION\"; fi; "
        + "if [ \"$TIMEOPS_MODULE_CREATE_NAMESPACE\" = true ]; then set -- \"$@\" --create-namespace; fi; "
        + "if [ \"$TIMEOPS_MODULE_WAIT\" = true ]; then set -- \"$@\" --wait; fi; "
        // Helm 4 renamed --atomic to --rollback-on-failure (as Ansible maps it).
        + "if [ \"$TIMEOPS_MODULE_ATOMIC\" = true ]; then if \"$h\" version --template '{{.Version}}' | grep -q '^v3\\.'; "
        + "then set -- \"$@\" --atomic; else set -- \"$@\" --rollback-on-failure; fi; fi; "
        + "\"$h\" \"$@\"";
    private const string UninstallScript = Prelude
        + "set -- uninstall \"$TIMEOPS_MODULE_NAME\" -n \"$TIMEOPS_MODULE_NAMESPACE\" --timeout \"$TIMEOPS_MODULE_TIMEOUT\"; "
        + "if [ \"$TIMEOPS_MODULE_PURGE\" != true ]; then set -- \"$@\" --keep-history; fi; "
        + "if [ \"$TIMEOPS_MODULE_WAIT\" = true ]; then set -- \"$@\" --wait; fi; "
        + "\"$h\" \"$@\"";

    private static readonly IReadOnlyList<string> States = [StatePresent, StateAbsent];

    public static class Phases
    {
        public const string Read = "read";
        public const string RepoUpdate = "repo-update";
        public const string Apply = "apply";
        public const string Uninstall = "uninstall";
    }

    public sealed record Args(
        string Name,
        string Namespace,
        bool Present,
        string? ChartRef,
        string? ChartRepoUrl,
        string? ChartVersion,
        object? Values,
        bool CreateNamespace,
        bool Wait,
        bool Atomic,
        string Timeout,
        bool UpdateRepoCache,
        bool Purge,
        string? Kubeconfig,
        string BinaryPath);

    /// <summary>A release's state as helm reports it.</summary>
    private sealed record Release(string Chart, string Version, string Status, JsonNode Values);

    /// <summary>Release names: DNS-1123 subdomain, at most 53 characters (helm's limit).</summary>
    [GeneratedRegex("^[a-z0-9]([-a-z0-9]{0,51}[a-z0-9])?$")]
    private static partial Regex ReleaseNameRegex();

    [GeneratedRegex("^[a-z0-9]([-a-z0-9]{0,61}[a-z0-9])?$")]
    private static partial Regex NamespaceRegex();

    /// <summary>repo/chart, an OCI or HTTPS reference, or an absolute path on the machine.</summary>
    [GeneratedRegex("^(oci://|https?://|/)?[A-Za-z0-9._~@:/+-]+$")]
    private static partial Regex ChartRefRegex();

    /// <summary>A version or a constraint (<c>15.0.0</c>, <c>~1.2</c>, <c>&gt;=1.0 &lt;2.0</c>).</summary>
    [GeneratedRegex("^[A-Za-z0-9.+_~^<>=*|, -]+$")]
    private static partial Regex VersionRegex();

    /// <summary>A Go duration (<c>5m0s</c>, <c>90s</c>, <c>1h30m</c>).</summary>
    [GeneratedRegex("^([0-9]+(\\.[0-9]+)?(ns|us|µs|ms|s|m|h))+$")]
    private static partial Regex DurationRegex();

    [GeneratedRegex("^https?://[^\\s]+$")]
    private static partial Regex UrlRegex();

    public string Name => ModuleName;

    public object ParseArgs(ModuleArgs args)
    {
        args.RejectUnknown(NameArg, ReleaseNameArg, NamespaceArg, ReleaseNamespaceArg, ChartRefArg, ChartRepoUrlArg, ChartVersionArg,
            StateArg, ReleaseStateArg, ValuesArg, ReleaseValuesArg, CreateNamespaceArg, WaitArg, AtomicArg, TimeoutArg,
            UpdateRepoCacheArg, PurgeArg, KubeconfigArg, KubeconfigPathArg, BinaryPathArg);
        var name = Aliased(args, NameArg, ReleaseNameArg, required: true)!;
        var ns = Aliased(args, NamespaceArg, ReleaseNamespaceArg, required: true)!;
        var stateArg = args.Has(ReleaseStateArg) ? ReleaseStateArg : StateArg;
        if (args.Has(StateArg) && args.Has(ReleaseStateArg)) throw args.Error(ReleaseStateArg, $"cannot be combined with `{StateArg}`");
        var present = args.OneOf(stateArg, States, StatePresent) == StatePresent;
        var chartRef = args.OptionalString(ChartRefArg);
        if (present && string.IsNullOrWhiteSpace(chartRef)) throw args.Error(ChartRefArg, "is required when the release is present");
        var timeout = args.OptionalString(TimeoutArg) ?? DefaultTimeout;
        if (!DurationRegex().IsMatch(timeout)) throw args.Error(TimeoutArg, "must be a duration like \"5m0s\"");

        var valuesArg = args.Has(ReleaseValuesArg) ? ReleaseValuesArg : ValuesArg;
        if (args.Has(ValuesArg) && args.Has(ReleaseValuesArg)) throw args.Error(ReleaseValuesArg, $"cannot be combined with `{ValuesArg}`");
        var values = args.Raw(valuesArg);
        if (values is not null and not IDictionary) throw args.Error(valuesArg, "must be a mapping");

        return new Args(name, ns, present, chartRef, args.OptionalString(ChartRepoUrlArg), args.OptionalString(ChartVersionArg), values,
            args.Bool(CreateNamespaceArg, false), args.Bool(WaitArg, false), args.Bool(AtomicArg, false), timeout,
            args.Bool(UpdateRepoCacheArg, false), args.Bool(PurgeArg, true), Aliased(args, KubeconfigArg, KubeconfigPathArg, required: false),
            args.OptionalString(BinaryPathArg) ?? DefaultBinary);
    }

    public async Task<ModuleResult> ExecuteAsync(object raw, Func<string, string> expand, IModuleShell shell, bool checkMode, CancellationToken ct)
    {
        var args = (Args)raw;
        var env = Environment(args, expand);
        var values = HelmValues.ToJson(args.Values, expand);
        var valuesJson = values.ToJsonString();
        if (Encoding.UTF8.GetByteCount(valuesJson) > MaxValuesBytes) throw new ModuleFailedException($"`values` is larger than {MaxValuesBytes} bytes");

        var before = await ReadAsync(shell, env, ct);
        var diff = args.Present ? UpgradeDiff(before, env, values) : UninstallDiff(before, env);
        if (diff is null) return new ModuleResult(Changed: false);
        if (checkMode) return new ModuleResult(Changed: true, Diff: diff);

        if (args.Present)
        {
            env[ValuesVariable] = Convert.ToBase64String(Encoding.UTF8.GetBytes(valuesJson));
            if (args.UpdateRepoCache) await RequireAsync(shell, Phases.RepoUpdate, RepoUpdateScript, env, ct);
            await RequireAsync(shell, Phases.Apply, ApplyScript, env, ct);
        }
        else
        {
            await RequireAsync(shell, Phases.Uninstall, UninstallScript, env, ct);
        }

        var after = await ReadAsync(shell, env, ct);
        var remaining = args.Present ? UpgradeDiff(after, env, values) : UninstallDiff(after, env);
        if (remaining is not null) throw new ModuleFailedException($"release did not reach the desired state: {remaining}");
        return new ModuleResult(Changed: true, Diff: diff);
    }

    private static Dictionary<string, string> Environment(Args args, Func<string, string> expand)
    {
        var name = expand(args.Name).Trim();
        var ns = expand(args.Namespace).Trim();
        if (!ReleaseNameRegex().IsMatch(name)) throw new ModuleFailedException($"'{name}' is not a valid release name (lowercase DNS name, at most 53 characters)");
        if (!NamespaceRegex().IsMatch(ns)) throw new ModuleFailedException($"'{ns}' is not a valid namespace");
        var chart = args.ChartRef is null ? "" : expand(args.ChartRef).Trim();
        if (args.Present && !ChartRefRegex().IsMatch(chart)) throw new ModuleFailedException($"'{chart}' is not a valid chart_ref");
        var repoUrl = args.ChartRepoUrl is null ? "" : expand(args.ChartRepoUrl).Trim();
        if (repoUrl.Length > 0 && !UrlRegex().IsMatch(repoUrl)) throw new ModuleFailedException($"'{repoUrl}' is not a valid chart_repo_url");
        var version = args.ChartVersion is null ? "" : expand(args.ChartVersion).Trim();
        if (version.Length > 0 && !VersionRegex().IsMatch(version)) throw new ModuleFailedException($"'{version}' is not a valid chart_version");
        var kubeconfig = args.Kubeconfig is null ? "" : ModulePaths.Absolute(expand(args.Kubeconfig), KubeconfigArg);
        var binary = expand(args.BinaryPath).Trim();
        if (binary != DefaultBinary) binary = ModulePaths.Absolute(binary, BinaryPathArg);

        return new Dictionary<string, string>
        {
            [HelmVariable] = binary,
            [KubeconfigVariable] = kubeconfig,
            [NameVariable] = name,
            [NamespaceVariable] = ns,
            [ChartVariable] = chart,
            [RepoUrlVariable] = repoUrl,
            [VersionVariable] = version,
            [CreateNamespaceVariable] = args.CreateNamespace ? True : False,
            [WaitVariable] = args.Wait ? True : False,
            [AtomicVariable] = args.Atomic ? True : False,
            [TimeoutVariable] = args.Timeout,
            [UpdateRepoCacheVariable] = args.UpdateRepoCache ? True : False,
            [PurgeVariable] = args.Purge ? True : False,
        };
    }

    /// <summary>Null when the release is deployed as asked; otherwise what install/upgrade changes (never the values).</summary>
    private static string? UpgradeDiff(Release? release, IReadOnlyDictionary<string, string> env, JsonNode values)
    {
        var name = env[NameVariable];
        var chart = env[ChartVariable];
        var version = env[VersionVariable];
        if (release is null || release.Status == StatusUninstalled)
            return $"install {name} ({chart} {(version.Length > 0 ? version : Latest)}) in {env[NamespaceVariable]}";

        var changes = new List<string>();
        var chartName = ChartName(chart);
        if (chartName is not null && chartName != release.Chart)
            changes.Add(string.Format(CultureInfo.InvariantCulture, ChartFormat, release.Chart, chartName));
        if (version.Length > 0 && IsExactVersion(version) && version.TrimStart('v') != release.Version.TrimStart('v'))
            changes.Add(string.Format(CultureInfo.InvariantCulture, VersionFormat, release.Version, version));
        if (!JsonNode.DeepEquals(release.Values, values)) changes.Add(ValuesChanged);
        if (release.Status != StatusDeployed) changes.Add(string.Format(CultureInfo.InvariantCulture, StatusFormat, release.Status));
        return changes.Count == 0 ? null : $"upgrade {name}: {string.Join(ChangeSeparator, changes)}";
    }

    private static string? UninstallDiff(Release? release, IReadOnlyDictionary<string, string> env) =>
        release is null || release.Status == StatusUninstalled ? null : $"uninstall {env[NameVariable]} from {env[NamespaceVariable]}";

    /// <summary>The chart's name in a repo/chart or OCI reference; null for a path or URL to a package (not compared).</summary>
    private static string? ChartName(string chartRef)
    {
        if (chartRef.StartsWith('/') || chartRef.EndsWith(".tgz", StringComparison.Ordinal)) return null;
        if (chartRef.StartsWith("http", StringComparison.Ordinal)) return null;
        var name = chartRef[(chartRef.LastIndexOf('/') + 1)..];
        var at = name.IndexOfAny([':', '@']);
        return at > 0 ? name[..at] : name;
    }

    /// <summary>A constraint (<c>~1.2</c>, <c>&gt;=1</c>) cannot be compared with the deployed version: it is not compared.</summary>
    private static bool IsExactVersion(string version) => version.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '+');

    private static async Task<Release?> ReadAsync(IModuleShell shell, IReadOnlyDictionary<string, string> env, CancellationToken ct)
    {
        var (exit, output) = await shell.RunAsync(Phases.Read, ReadScript, env, ct);
        if (exit == HelmMissingExit) throw new ModuleFailedException($"helm is not installed ({env[HelmVariable]}); run the helm-cli profile first");
        if (exit != 0) throw new ModuleFailedException($"reading release {env[NameVariable]} exited with {exit}");
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines is [Absent]) return null;
        if (lines.Length < 2) throw new ModuleFailedException("unexpected output from helm get metadata/values");
        try
        {
            var metadata = JsonNode.Parse(lines[0])!;
            var values = JsonNode.Parse(lines[1]) ?? new JsonObject();
            return new Release((string?)metadata["chart"] ?? "", (string?)metadata["version"] ?? "", (string?)metadata["status"] ?? "", values);
        }
        catch (JsonException error)
        {
            throw new ModuleFailedException($"unreadable helm output: {error.Message}");
        }
    }

    private static async Task RequireAsync(IModuleShell shell, string phase, string script, IReadOnlyDictionary<string, string> env,
        CancellationToken ct)
    {
        var (exit, _) = await shell.RunAsync(phase, script, env, ct);
        if (exit == HelmMissingExit) throw new ModuleFailedException($"helm is not installed ({env[HelmVariable]})");
        if (exit != 0) throw new ModuleFailedException($"helm {phase} exited with {exit}");
    }

    private static string? Aliased(ModuleArgs args, string name, string alias, bool required)
    {
        if (args.Has(name) && args.Has(alias)) throw args.Error(alias, $"cannot be combined with `{name}`");
        return args.Has(alias) ? args.RequiredString(alias) : required ? args.RequiredString(name) : args.OptionalString(name);
    }
}

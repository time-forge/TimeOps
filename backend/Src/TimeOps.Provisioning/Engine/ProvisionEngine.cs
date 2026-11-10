using System.Diagnostics;
using System.Globalization;
using System.Text;
using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning.Engine;

public enum StepStatus
{
    Ok,
    Changed,
    Failed,
    Skipped,
}

public sealed record StepResult(StepStatus Status, string? Message, TimeSpan Duration);

public sealed record ProvisionResult(bool Succeeded, IReadOnlyList<StepResult> Steps);

/// <param name="CheckMode">Plan: only `check` commands run; nothing is changed. A step that would change reports
/// <see cref="StepStatus.Changed"/>; one whose outcome cannot be predicted reports <see cref="StepStatus.Skipped"/>.</param>
/// <param name="IsRoot">The SSH user is root: `become` needs no sudo.</param>
/// <param name="SshPort">Exported as <c>TIMEOPS_SSH_PORT</c> (e.g. keep it open in a firewall).</param>
public sealed record ProvisionOptions(bool CheckMode, bool IsRoot, TimeSpan DefaultStepTimeout, int SshPort = 22);

/// <summary>Receives step events and (masked) output lines. The engine never persists anything itself.</summary>
public interface IProvisionReporter
{
    Task StepStartedAsync(int index, ProfileStep step, CancellationToken ct);

    /// <summary>One output line, already masked. <paramref name="isError"/>: stderr.</summary>
    void Line(int index, string text, bool isError);

    Task StepFinishedAsync(int index, ProfileStep step, StepResult result, CancellationToken ct);
}

/// <summary>
/// Applies a profile to one machine: per step `check` (exit 0 = desired state) → `run` only when needed → `check`
/// again. The first failed step stops the run. Inputs and outputs reach commands as environment variables whose values
/// travel base64-encoded, so no value is ever parsed by the remote shell.
/// </summary>
public static class ProvisionEngine
{
    public const string InputPrefix = "TIMEOPS_INPUT_";
    public const string OutputPrefix = "TIMEOPS_OUTPUT_";
    public const string SshPortVariable = "TIMEOPS_SSH_PORT";

    /// <summary>
    /// Fixed command line (no value in it): the script arrives on stdin into a private temp file (umask 077), then
    /// runs with stdin closed, so profile commands cannot read the rest of the script. Wrapped in `sh -c` so any login
    /// shell (fish, zsh) runs it the same.
    /// </summary>
    private const string RunnerFormat =
        "sh -c 'umask 077; f=$(mktemp) || exit 125; cat > \"$f\"; {0} \"$f\" < /dev/null; rc=$?; rm -f \"$f\"; exit $rc'";
    private const string WouldChange = "would change (plan)";
    private const string WouldChangeFormat = "would change: {0}";
    private const string RetryingFormat = "retrying ({0}/{1}) in {2}s: {3}";
    /// <summary>First line of every module script (lets tests and logs tell module phases apart).</summary>
    public const string ModuleMarkerFormat = "# timeops-module: {0} {1}";
    private const string WouldRun = "would run (plan)";
    private const string StillFailing = "`check` still fails after `run`";
    private const string SensitiveLine = "**** (sensitive output hidden)";
    private const string CheckOnlyFailed = "`check` failed and the step has no `run`";
    private const string ConnectivityLost = "A new SSH connection failed after this step: {0}";

    public static async Task<ProvisionResult> ApplyAsync(
        IRemoteShell shell,
        Func<CancellationToken, Task<IRemoteShell>>? reconnect,
        Profile profile,
        IReadOnlyDictionary<string, string> inputs,
        ProvisionOptions options,
        IProvisionReporter reporter,
        CancellationToken ct)
    {
        var values = ProfileInputs.Resolve(profile, inputs);
        var masker = new Masker(profile.Inputs.Where(i => i.Sensitive && values.ContainsKey(i.Name)).Select(i => values[i.Name]));
        var env = values.ToDictionary(kv => InputPrefix + kv.Key.ToUpperInvariant(), kv => kv.Value, StringComparer.Ordinal);
        env[SshPortVariable] = options.SshPort.ToString(CultureInfo.InvariantCulture);
        var results = new List<StepResult>();

        for (var index = 0; index < profile.Steps.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var step = profile.Steps[index];
            await reporter.StepStartedAsync(index, step, ct);
            var watch = Stopwatch.StartNew();
            var (status, message) = await RunStepAsync(shell, reconnect, step, index, env, masker, options, reporter, ct);
            // Ansible `retries`/`delay` (until: result is succeeded): apply only, never in plan.
            for (var attempt = 1; status == StepStatus.Failed && !options.CheckMode && attempt <= step.Retries; attempt++)
            {
                reporter.Line(index, masker.Mask(string.Format(CultureInfo.InvariantCulture, RetryingFormat, attempt, step.Retries,
                    step.DelaySeconds, message)), false);
                await Task.Delay(TimeSpan.FromSeconds(step.DelaySeconds), ct);
                (status, message) = await RunStepAsync(shell, reconnect, step, index, env, masker, options, reporter, ct);
            }
            var result = new StepResult(status, message is null ? null : masker.Mask(message), watch.Elapsed);
            results.Add(result);
            await reporter.StepFinishedAsync(index, step, result, ct);
            if (status == StepStatus.Failed) return new ProvisionResult(false, results);
        }

        return new ProvisionResult(true, results);
    }

    private static async Task<(StepStatus, string?)> RunStepAsync(IRemoteShell shell, Func<CancellationToken, Task<IRemoteShell>>? reconnect,
        ProfileStep step, int index, Dictionary<string, string> env, Masker masker, ProvisionOptions options, IProvisionReporter reporter,
        CancellationToken ct)
    {
        var timeout = step.TimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : options.DefaultStepTimeout;
        var become = step.Become && !options.IsRoot;

        try
        {
            if (step.Module is { } call)
                return await RunModuleAsync(shell, reconnect, step, call, become, index, env, masker, options, reporter, timeout, ct);

            if (step.Check is { } check)
            {
                var checkRun = await ExecuteAsync(shell, check, become, step.Sensitive, env, index, masker, reporter, timeout, ct);
                if (checkRun.Exit == 0)
                {
                    if (step.Run is null) Capture(step, checkRun.StdOut, env, masker);
                    return (StepStatus.Ok, null);
                }
                // Ansible check mode: a step that would change reports `changed` (unless `changedWhen: false`).
                if (options.CheckMode) return step.ChangedWhenFalse ? (StepStatus.Ok, null) : (StepStatus.Changed, WouldChange);
            }
            else if (options.CheckMode)
            {
                return (StepStatus.Skipped, WouldRun);
            }

            if (step.Run is null) return (StepStatus.Failed, CheckOnlyFailed);
            var run = await ExecuteAsync(shell, step.Run, become, step.Sensitive, env, index, masker, reporter, timeout, ct);
            if (run.Exit != 0) return (StepStatus.Failed, $"`run` exited with {run.Exit.ToString(CultureInfo.InvariantCulture)}");
            Capture(step, run.StdOut, env, masker);

            if (step.Check is { } recheck)
            {
                var again = await ExecuteAsync(shell, recheck, become, step.Sensitive, env, index, masker, reporter, timeout, ct);
                if (again.Exit != 0) return (StepStatus.Failed, StillFailing);
            }

            if (await VerifyConnectivityAsync(step, reconnect, ct) is { } lost) return (StepStatus.Failed, lost);

            return (step.ChangedWhenFalse ? StepStatus.Ok : StepStatus.Changed, null);
        }
        catch (SshConnectException error)
        {
            return (StepStatus.Failed, error.Message);
        }
        catch (ModuleFailedException error)
        {
            return (StepStatus.Failed, error.Message);
        }
    }

    private static async Task<(StepStatus, string?)> RunModuleAsync(IRemoteShell shell, Func<CancellationToken, Task<IRemoteShell>>? reconnect,
        ProfileStep step, ModuleCall call, bool become, int index, Dictionary<string, string> env, Masker masker, ProvisionOptions options,
        IProvisionReporter reporter, TimeSpan timeout, CancellationToken ct)
    {
        var moduleShell = new ModuleShell(shell, call.Module.Name, become, step.Sensitive, env, index, masker, reporter, timeout);
        var result = await call.Module.ExecuteAsync(call.Args, text => ValueExpander.Expand(text, env), moduleShell, options.CheckMode, ct);
        var diff = result.Diff is null ? null : masker.Mask(result.Diff);

        if (options.CheckMode)
        {
            if (result.WouldRun) return (StepStatus.Skipped, WouldRun);
            if (!result.Changed || step.ChangedWhenFalse) return (StepStatus.Ok, null);
            return (StepStatus.Changed, diff is null ? WouldChange : string.Format(CultureInfo.InvariantCulture, WouldChangeFormat, diff));
        }

        if (result.Output is { } output) Capture(step, output, env, masker);
        if (!result.Changed || step.ChangedWhenFalse) return (StepStatus.Ok, null);
        if (await VerifyConnectivityAsync(step, reconnect, ct) is { } lost) return (StepStatus.Failed, lost);
        return (StepStatus.Changed, diff);
    }

    /// <summary>Null when the step does not ask for it or a new SSH connection works.</summary>
    private static async Task<string?> VerifyConnectivityAsync(ProfileStep step, Func<CancellationToken, Task<IRemoteShell>>? reconnect,
        CancellationToken ct)
    {
        if (!step.VerifyConnectivity || reconnect is null) return null;
        try
        {
            await using var probe = await reconnect(ct);
            return null;
        }
        catch (SshConnectException error)
        {
            return string.Format(CultureInfo.InvariantCulture, ConnectivityLost, error.Message);
        }
    }

    /// <summary>Runs module scripts like shell steps (same become, timeout, masking and log), marker line first.</summary>
    private sealed class ModuleShell(IRemoteShell shell, string module, bool become, bool sensitive, Dictionary<string, string> env, int index,
        Masker masker, IProvisionReporter reporter, TimeSpan timeout) : IModuleShell
    {
        public async Task<(int Exit, string StdOut)> RunAsync(string phase, string script, IReadOnlyDictionary<string, string> moduleEnv,
            CancellationToken ct)
        {
            var merged = new Dictionary<string, string>(env, StringComparer.Ordinal);
            foreach (var (name, value) in moduleEnv) merged[name] = value;
            var command = string.Format(CultureInfo.InvariantCulture, ModuleMarkerFormat, module, phase) + "\n" + script;
            return await ExecuteAsync(shell, command, become, sensitive, merged, index, masker, reporter, timeout, ct);
        }
    }

    /// <summary>An `output` step exports its trimmed stdout for later steps; a sensitive one is masked from now on.</summary>
    private static void Capture(ProfileStep step, string stdout, Dictionary<string, string> env, Masker masker)
    {
        if (step.Output is null) return;
        var value = stdout.Trim();
        env[OutputPrefix + step.Output.ToUpperInvariant()] = value;
        if (step.Sensitive) masker.Add(value);
    }

    private static async Task<(int Exit, string StdOut)> ExecuteAsync(IRemoteShell shell, string command, bool become, bool sensitive,
        Dictionary<string, string> env, int index, Masker masker, IProvisionReporter reporter, TimeSpan timeout, CancellationToken ct)
    {
        var stdout = new StringBuilder();
        var runner = string.Format(CultureInfo.InvariantCulture, RunnerFormat, become ? RemoteScript.Sudo : RemoteScript.Shell);
        var exit = await shell.RunStreamingAsync(runner, Script(env, command),
            timeout,
            (line, isError) =>
            {
                if (!isError) stdout.AppendLine(line);
                // A sensitive step's output is its secret (e.g. a token): never logged, not even before it is captured.
                reporter.Line(index, sensitive ? SensitiveLine : masker.Mask(line), isError);
            },
            ct);
        return (exit, stdout.ToString());
    }

    /// <summary>Exports first (values base64 → decoded on the machine), then the profile's command as written.</summary>
    internal static string Script(IReadOnlyDictionary<string, string> env, string command)
    {
        var script = new StringBuilder();
        foreach (var (name, value) in env)
            script.Append(name).Append("=\"$(printf '%s' '").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)))
                .Append("' | base64 -d)\"; export ").Append(name).Append('\n');
        return script.Append(command).Append('\n').ToString();
    }

    /// <summary>Replaces sensitive values with "****" (longest first, so overlapping values never leak a suffix).</summary>
    private sealed class Masker
    {
        private const string Mask_ = "****";
        /// <summary>Lines of a multi-line secret shorter than this are not masked on their own (too likely to be common text).</summary>
        private const int MinLineLength = 4;

        private readonly List<string> _secrets = [];

        public Masker(IEnumerable<string> initial)
        {
            foreach (var secret in initial) Add(secret);
        }

        public void Add(string secret)
        {
            if (secret.Length == 0) return;
            _secrets.Add(secret);
            // Output is masked line by line, so each line of a multi-line secret (a key, a kubeconfig) is a secret too.
            foreach (var line in secret.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.Length >= MinLineLength && trimmed != secret) _secrets.Add(trimmed);
            }
        }

        public string Mask(string text) =>
            _secrets.OrderByDescending(s => s.Length).Aggregate(text, (current, secret) => current.Replace(secret, Mask_, StringComparison.Ordinal));
    }
}

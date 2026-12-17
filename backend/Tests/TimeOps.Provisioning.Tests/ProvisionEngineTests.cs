using System.Text;
using TimeOps.Provisioning.Engine;
using TimeOps.Provisioning.Profiles;
using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class ProvisionEngineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Profile Profile(string steps, string inputs = "") => ProfileParser.Parse($$"""
        apiVersion: timeops/v1
        kind: Profile
        metadata: { name: t }
        spec:
          inputs: {{{inputs}}}
          steps:
        {{steps}}
        """, "t.yaml");

    private static ProvisionOptions Options(bool checkMode = false, bool root = true) =>
        new(checkMode, root, TimeSpan.FromSeconds(30));

    [Fact]
    public async Task ModuleStep_ChangedWhenFalse_ReportsOk()
    {
        var shell = new ScriptedShell().On("uptime", 0, "12.3");

        var result = await ProvisionEngine.ApplyAsync(shell, null,
            Profile("    - { name: S, module: { shell: { cmd: uptime } }, changedWhen: false }"),
            new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Ok, Assert.Single(result.Steps).Status);
    }

    [Fact]
    public async Task ShellStep_ChangedWhenFalse_ReportsOk()
    {
        var shell = new ScriptedShell().On("uptime", 0);

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, run: uptime, changedWhen: false }"),
            new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Ok, Assert.Single(result.Steps).Status);
    }

    [Fact]
    public async Task ModuleStep_ScriptStartsWithMarker_AndOutputFlows()
    {
        var shell = new ScriptedShell().On("read-it", 0, "v1").On("use-it", 0);

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("""
                - { name: A, module: { shell: { cmd: read-it } }, output: value }
                - { name: B, run: use-it }
            """), new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.True(result.Succeeded);
        Assert.Contains(shell.Decoded, s => s.Split('\n').Contains("# timeops-module: shell run"));
        Assert.Contains(shell.Decoded, s => s.Contains("TIMEOPS_OUTPUT_VALUE", StringComparison.Ordinal) && s.Contains("use-it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ModuleStep_Plan_WouldRun_IsSkipped()
    {
        var shell = new ScriptedShell();

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, module: { shell: { cmd: install } } }"),
            new Dictionary<string, string>(), Options(checkMode: true), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Skipped, result.Steps[0].Status);
        Assert.Equal("would run (plan)", result.Steps[0].Message);
        Assert.Empty(shell.Commands);
    }

    [Fact]
    public async Task Retries_FailedStepRetriedThenSucceeds_IsChangedAndLogsRetry()
    {
        var shell = new ScriptedShell().OnSequence("flaky", [1, 0]);
        var reporter = new RecordingReporter();

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, run: flaky, retries: 2, delaySeconds: 1 }"),
            new Dictionary<string, string>(), Options(), reporter, Ct);

        Assert.Equal(StepStatus.Changed, Assert.Single(result.Steps).Status);
        Assert.Contains(reporter.Lines, l => l.StartsWith("retrying (1/2) in 1s", StringComparison.Ordinal));
        Assert.Equal(2, shell.Commands.Count);
    }

    [Fact]
    public async Task Retries_AllAttemptsFail_FailsAfterRetries()
    {
        var shell = new ScriptedShell().On("broken", 1);

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, run: broken, retries: 1, delaySeconds: 1 }"),
            new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Failed, Assert.Single(result.Steps).Status);
        Assert.Equal(2, shell.Commands.Count);
    }

    [Fact]
    public async Task Retries_NotUsedInPlan()
    {
        var shell = new ScriptedShell().On("is-done", 1);

        var result = await ProvisionEngine.ApplyAsync(shell, null,
            Profile("    - { name: S, check: is-done, run: x, retries: 3, delaySeconds: 1 }"),
            new Dictionary<string, string>(), Options(checkMode: true), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Changed, result.Steps[0].Status);
        Assert.Single(shell.Commands);
    }

    [Fact]
    public async Task Retries_CancelledDuringDelay_Stops()
    {
        var shell = new ScriptedShell().On("broken", 1);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        shell.OnRun = _ => cts.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProvisionEngine.ApplyAsync(shell, null,
            Profile("    - { name: S, run: broken, retries: 5, delaySeconds: 30 }"),
            new Dictionary<string, string>(), Options(), new RecordingReporter(), cts.Token));

        Assert.Single(shell.Commands);
    }

    [Fact]
    public async Task Step_CheckPasses_IsOkAndRunIsSkipped()
    {
        var shell = new ScriptedShell().On("is-done", 0).On("do-it", 0);
        var reporter = new RecordingReporter();

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, check: is-done, run: do-it }"),
            new Dictionary<string, string>(), Options(), reporter, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(StepStatus.Ok, Assert.Single(result.Steps).Status);
        Assert.DoesNotContain(shell.Commands, c => c.Contains("do-it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Step_CheckFailsThenPassesAfterRun_IsChanged()
    {
        var shell = new ScriptedShell().OnSequence("is-done", 1, 0).On("do-it", 0, "installed");
        var reporter = new RecordingReporter();

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, check: is-done, run: do-it }"),
            new Dictionary<string, string>(), Options(), reporter, Ct);

        Assert.Equal(StepStatus.Changed, Assert.Single(result.Steps).Status);
        Assert.Contains("installed", reporter.Lines);
    }

    [Fact]
    public async Task Step_StillFailingAfterRun_FailsAndStopsTheRun()
    {
        var shell = new ScriptedShell().On("is-done", 1).On("do-it", 0).On("second", 0);
        var profile = Profile("    - { name: S, check: is-done, run: do-it }\n    - { name: T, run: second }");

        var result = await ProvisionEngine.ApplyAsync(shell, null, profile, new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(StepStatus.Failed, Assert.Single(result.Steps).Status);
        Assert.DoesNotContain(shell.Commands, c => c.Contains("second", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Step_RunExitsNonZero_Fails()
    {
        var shell = new ScriptedShell().On("do-it", 3, "boom");

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, run: do-it }"),
            new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Failed, result.Steps[0].Status);
        Assert.Contains("3", result.Steps[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckMode_NeverRuns_AndReportsWhatWouldChange()
    {
        var shell = new ScriptedShell().On("is-done", 1).On("do-it", 0);

        var result = await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, check: is-done, run: do-it }"),
            new Dictionary<string, string>(), Options(checkMode: true), new RecordingReporter(), Ct);

        Assert.True(result.Succeeded);
        // Check mode: a step that would change reports `changed`; only unpredictable steps are skipped.
        Assert.Equal(StepStatus.Changed, result.Steps[0].Status);
        Assert.Contains("would change", result.Steps[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(shell.Commands, c => c.Contains("do-it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckMode_ChangedWhenFalse_IsOk()
    {
        var shell = new ScriptedShell().On("is-done", 1);

        var result = await ProvisionEngine.ApplyAsync(shell, null,
            Profile("    - { name: S, check: is-done, run: do-it, changedWhen: false }"),
            new Dictionary<string, string>(), Options(checkMode: true), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Ok, result.Steps[0].Status);
        Assert.DoesNotContain(shell.Commands, c => c.Contains("do-it", StringComparison.Ordinal));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Outputs_FlowToLaterSteps_AndSensitiveOnesAreMasked()
    {
        var shell = new ScriptedShell().On("cat /token", 0, "s3cret-token").On("use-it", 0, "got s3cret-token");
        var reporter = new RecordingReporter();
        var profile = Profile("""
                - { name: Read, run: cat /token, output: node_token, sensitive: true }
                - { name: Use, run: use-it }
            """);

        var result = await ProvisionEngine.ApplyAsync(shell, null, profile, new Dictionary<string, string>(), Options(), reporter, Ct);

        Assert.True(result.Succeeded);
        Assert.Contains(shell.Decoded, s => s.Contains("TIMEOPS_OUTPUT_NODE_TOKEN", StringComparison.Ordinal) && s.Contains("use-it", StringComparison.Ordinal));
        Assert.DoesNotContain(reporter.Lines, l => l.Contains("s3cret-token", StringComparison.Ordinal));
        Assert.Contains("got ****", reporter.Lines);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Inputs_TravelBase64Encoded_SoHostileValuesAreNeverParsed()
    {
        const string hostile = "'; rm -rf / # $(reboot) `id`";
        var shell = new ScriptedShell().On("echo", 0);
        var profile = Profile("    - { name: S, run: echo \"$TIMEOPS_INPUT_NAME\" }", "name: { type: string }");

        await ProvisionEngine.ApplyAsync(shell, null, profile, new Dictionary<string, string> { ["name"] = hostile },
            Options(), new RecordingReporter(), Ct);

        var script = Assert.Single(shell.Decoded);
        Assert.DoesNotContain(hostile, script, StringComparison.Ordinal);
        Assert.DoesNotContain("reboot", script, StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(hostile)), script, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task SensitiveInputs_AreMaskedInLogs()
    {
        var shell = new ScriptedShell().On("login", 0, "using pw hunter2!");
        var reporter = new RecordingReporter();
        var profile = Profile("    - { name: S, run: login }", "pw: { type: string, sensitive: true }");

        await ProvisionEngine.ApplyAsync(shell, null, profile, new Dictionary<string, string> { ["pw"] = "hunter2!" },
            Options(), reporter, Ct);

        Assert.Contains("using pw ****", reporter.Lines);
    }

    [Fact]
    public async Task Become_RunsUnderSudoUnlessRoot()
    {
        var asUser = new ScriptedShell().On("x", 0);
        var asRoot = new ScriptedShell().On("x", 0);
        var profile = Profile("    - { name: S, run: x, become: true }");

        await ProvisionEngine.ApplyAsync(asUser, null, profile, new Dictionary<string, string>(), Options(root: false), new RecordingReporter(), Ct);
        await ProvisionEngine.ApplyAsync(asRoot, null, profile, new Dictionary<string, string>(), Options(root: true), new RecordingReporter(), Ct);

        Assert.Contains("sudo -n sh", asUser.Commands.Single(), StringComparison.Ordinal);
        Assert.DoesNotContain("sudo", asRoot.Commands.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerifyConnectivity_FailingReconnect_FailsTheStep()
    {
        var shell = new ScriptedShell().On("ufw enable", 0);
        var profile = Profile("    - { name: Firewall, run: ufw enable, verifyConnectivity: true }");

        var result = await ProvisionEngine.ApplyAsync(shell,
            _ => throw new SshConnectException(SshFailure.Unreachable, "refused"),
            profile, new Dictionary<string, string>(), Options(), new RecordingReporter(), Ct);

        Assert.Equal(StepStatus.Failed, result.Steps[0].Status);
        Assert.Contains("new SSH connection", result.Steps[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inputs_MissingRequiredOrBadType_AreRejectedBeforeAnyCommand()
    {
        var profile = Profile("    - { name: S, run: x }", "v: { type: string, required: true }, n: { type: int }, u: { type: bool }");

        var error = Assert.Throws<ProfileInputException>(() =>
            ProfileInputs.Resolve(profile, new Dictionary<string, string> { ["n"] = "abc", ["u"] = "maybe", ["extra"] = "1" }));

        Assert.Equal(["extra", "n", "u", "v"], error.Errors.Keys.Order());
    }

    [Fact]
    public async Task Cancellation_StopsTheRun()
    {
        using var cts = new CancellationTokenSource();
        var shell = new ScriptedShell().On("first", 0).On("second", 0);
        shell.OnRun = command => { if (command.Contains("first", StringComparison.Ordinal)) cts.Cancel(); };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProvisionEngine.ApplyAsync(shell, null,
            Profile("    - { name: A, run: first }\n    - { name: B, run: second }"), new Dictionary<string, string>(),
            Options(), new RecordingReporter(), cts.Token));
        Assert.DoesNotContain(shell.Decoded, s => s.Contains("second", StringComparison.Ordinal));
    }
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Secrets_NeverAppearOnTheRemoteCommandLine()
    {
        var shell = new ScriptedShell().On("login", 0);
        var profile = Profile("    - { name: S, run: login }", "pw: { type: string, sensitive: true }");

        await ProvisionEngine.ApplyAsync(shell, null, profile, new Dictionary<string, string> { ["pw"] = "hunter2!" },
            Options(), new RecordingReporter(), Ct);

        var command = shell.Commands.Single();
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("hunter2!")), command, StringComparison.Ordinal);
        Assert.DoesNotContain("login", command, StringComparison.Ordinal); // the script itself travels on stdin
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task MultiLineSecrets_AreMaskedLineByLine()
    {
        var shell = new ScriptedShell().On("show", 0, "-----BEGIN KEY-----");
        var reporter = new RecordingReporter();
        var profile = Profile("    - { name: S, run: show }", "key: { type: string, sensitive: true }");

        await ProvisionEngine.ApplyAsync(shell, null, profile,
            new Dictionary<string, string> { ["key"] = "-----BEGIN KEY-----\nAAAA\n-----END KEY-----" }, Options(), reporter, Ct);

        Assert.DoesNotContain("-----BEGIN KEY-----", reporter.Lines);
    }

    [Fact]
    public async Task SshPort_IsAvailableToEveryStep()
    {
        var shell = new ScriptedShell().On("ufw", 0);

        await ProvisionEngine.ApplyAsync(shell, null, Profile("    - { name: S, run: ufw allow $TIMEOPS_SSH_PORT }"),
            new Dictionary<string, string>(), Options() with { SshPort = 2222 }, new RecordingReporter(), Ct);

        Assert.Contains("TIMEOPS_SSH_PORT=", shell.Decoded.Single(), StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("2222")), shell.Decoded.Single(), StringComparison.Ordinal);
    }
}

/// <summary>Answers by the first registered keyword found in the decoded script (base64 → sh).</summary>
internal sealed class ScriptedShell : IRemoteShell
{
    private readonly List<(string Keyword, Queue<int> Exits, string Output)> _rules = [];

    public List<string> Commands { get; } = [];
    public List<string> Decoded { get; } = [];
    public Action<string>? OnRun { get; set; }
    public HostKeyInfo HostKey { get; } = new("ssh-ed25519", "SHA256:test");

    public ScriptedShell On(string keyword, int exit, string output = "") => OnSequence(keyword, [exit], output);

    public ScriptedShell OnSequence(string keyword, int[] exits, string output = "")
    {
        _rules.Add((keyword, new Queue<int>(exits), output));
        return this;
    }

    public ScriptedShell OnSequence(string keyword, int first, int second) => OnSequence(keyword, [first, second]);

    public Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<int> RunStreamingAsync(string command, string? stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Commands.Add(command);
        var script = stdin ?? throw new InvalidOperationException("Profile scripts travel on stdin.");
        Decoded.Add(script);
        OnRun?.Invoke(script);
        var lastLine = script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        var rule = _rules.First(r => lastLine.Contains(r.Keyword, StringComparison.Ordinal));
        if (rule.Output.Length > 0) onLine(rule.Output, false);
        var exit = rule.Exits.Count > 1 ? rule.Exits.Dequeue() : rule.Exits.Peek();
        return Task.FromResult(exit);
    }

    public Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct) => throw new NotSupportedException();

    public Task<ILocalForward> ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class RecordingReporter : IProvisionReporter
{
    public List<string> Lines { get; } = [];

    public Task StepStartedAsync(int index, ProfileStep step, CancellationToken ct) => Task.CompletedTask;

    public void Line(int index, string text, bool isError) => Lines.Add(text);

    public Task StepFinishedAsync(int index, ProfileStep step, StepResult result, CancellationToken ct) => Task.CompletedTask;
}

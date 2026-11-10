using TimeOps.Application.Features.Profiles;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Engine;
using TimeOps.Provisioning.Profiles;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Runs;

/// <summary>Executes one run claimed by the worker: connect with the pinned key, apply the profile, record the outcome.</summary>
public sealed class RunExecutionService(
    IRunRepository runs,
    IServerRepository servers,
    ICredentialRepository credentials,
    ServerSsh ssh,
    ProfileCatalog catalog,
    RunInputVault vault,
    IRunEvents events,
    IRunLogBuffer buffer,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<RunExecutionService> logger) : IRunExecutionService
{
    private const string RootUser = "root";
    private const string Masked = "****";
    private const string ServerGone = "The server was deleted before the run started.";
    private const string ProfileGone = "The profile no longer exists in this version of TimeOps.";
    private const string SecretsLost = "Sensitive inputs are not stored and were lost when TimeOps restarted. Start the run again.";
    private const string CancelledStep = "Cancelled by a user.";
    private const string CredentialGone = "The server's credential no longer exists. Edit the server and enter it again.";
    private const string Stopped = "TimeOps stopped while the run was executing. Check the server, then start the run again.";
    private const string Unexpected = "The run failed unexpectedly. See the Api log for details.";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task ExecuteAsync(Guid runId, CancellationToken ct)
    {
        // Secrets of queued runs leave memory as soon as the run is picked up, whatever happens next.
        var vaulted = vault.Take(runId);
        var run = await runs.FindForExecutionAsync(runId, ct);
        if (run is null || run.Status != RunStatus.Running) return;

        await using (var reporter = new RunReporter(run, runs, events, buffer, options.Value, time, logger))
        {
            await events.StatusAsync(run.Id, run.ToResponse());
            RunStatus status;
            string? error;
            try
            {
                (status, error) = await ApplyAsync(run, reporter, vaulted, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // A user's cancel, or the Api stopping / losing its lease mid-run (the machine may be half-changed).
                (status, error) = cancellation.WasCancelledByUser(runId) ? (RunStatus.Cancelled, CancelledStep) : (RunStatus.Interrupted, Stopped);
            }
            catch (Exception unexpected)
            {
                logger.LogError(unexpected, "Run {RunId} failed unexpectedly", runId);
                (status, error) = (RunStatus.Failed, Unexpected);
            }

            if (status != RunStatus.Succeeded) await reporter.CloseOpenStepAsync(error ?? Unexpected);
            await reporter.FinishAsync(status, status == RunStatus.Cancelled ? null : error);
        }
        buffer.Clear(run.Id);
    }

    private async Task<(RunStatus, string?)> ApplyAsync(ProvisionRun run, RunReporter reporter,
        IReadOnlyDictionary<string, string>? vaulted, CancellationToken ct)
    {
        var server = await servers.FindAsync(run.WorkspaceId, run.ServerId, ct);
        if (server is null) return (RunStatus.Failed, ServerGone);
        // The run's own snapshot; runs created before snapshots fall back to the built-in profile by name.
        var profile = run.ProfileYaml is { } yaml ? ProfileParser.Parse(yaml, ProfileYaml.Source) : catalog.Find(run.Profile);
        if (profile is null) return (RunStatus.Failed, ProfileGone);
        var inputs = vaulted ?? JsonSerializer.Deserialize<Dictionary<string, string>>(run.InputsJson) ?? [];
        if (profile.Inputs.Any(i => i.Sensitive && inputs.TryGetValue(i.Name, out var v) && v == Masked)) return (RunStatus.Failed, SecretsLost);

        var credential = await credentials.FindAsync(run.WorkspaceId, server.CredentialId, ct);
        if (credential is null) return (RunStatus.Failed, CredentialGone);
        reporter.Start();
        try
        {
            await using var shell = await ssh.ConnectPinnedAsync(server, credential, ct);
            var result = await ProvisionEngine.ApplyAsync(shell,
                token => ssh.ConnectPinnedAsync(server, credential, token),
                profile, inputs,
                new ProvisionOptions(run.CheckMode, server.Username == RootUser, options.Value.DefaultStepTimeout, server.Port),
                reporter, ct);
            var failed = result.Steps.LastOrDefault(s => s.Status == StepStatus.Failed);
            return result.Succeeded ? (RunStatus.Succeeded, null) : (RunStatus.Failed, failed?.Message);
        }
        catch (SshConnectException error)
        {
            return (RunStatus.Failed, error.Message);
        }
    }
}

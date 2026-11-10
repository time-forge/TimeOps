using TimeOps.Application.Features.Profiles;
using System.Text.Json;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Profiles;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Runs;

public sealed class RunService(
    IRunRepository runs,
    IServerRepository servers,
    IWorkspaceRepository workspaces,
    IProfileRepository profiles,
    IProfileTemplateSource templates,
    IRunQueue queue,
    IRunCancellation cancellation,
    IRunLogBuffer buffer,
    IRunEvents events,
    RunInputVault vault,
    IValidator<StartRunRequest> validator,
    TimeProvider time) : IRunService
{
    private const int ListLimit = 100;
    private const string Masked = "****";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<RunResponse>> StartAsync(Guid workspaceId, Guid serverId, StartRunRequest request, string triggeredBy, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);
        var parsed = ProfileYaml.Parse(request.Yaml);
        if (parsed.IsFailed) return parsed.ToResult();
        var profile = parsed.Value;
        if (request.ProfileId is { } profileId && await profiles.FindAsync(workspaceId, profileId, ct) is null)
            return ProfileErrors.NotFound(profileId);
        var template = string.IsNullOrWhiteSpace(request.Template) ? null : request.Template.Trim();
        if (template is not null && await templates.FindAsync(template, ct) is null) return ProfileErrors.TemplateNotFound(template);

        IReadOnlyDictionary<string, string> inputs;
        try
        {
            inputs = ProfileInputs.Resolve(profile, request.Inputs ?? new Dictionary<string, string>());
        }
        catch (ProfileInputException error)
        {
            return RunErrors.InputInvalid(error.Errors);
        }

        if (server.Facts is { } facts && !profile.Supports.Allows(facts.OsId, facts.Arch))
            return RunErrors.UnsupportedServer(profile.Name, ServerMappings.OsLabel(facts) ?? facts.OsId, facts.Arch);
        if (await runs.HasActiveRunAsync(workspaceId, serverId, ct)) return RunErrors.ServerBusy(server.Name);

        var stored = inputs.ToDictionary(kv => kv.Key,
            kv => profile.Inputs.First(i => i.Name == kv.Key).Sensitive ? Masked : kv.Value, StringComparer.Ordinal);
        var run = new ProvisionRun(workspaceId, server, profile.Name, profile.ContentHash, request.CheckMode,
            JsonSerializer.Serialize(stored), profile.Steps.Count, triggeredBy, Now, request.Yaml, request.ProfileId, template);
        if (!await runs.TryAddAsync(run, ct)) return RunErrors.ServerBusy(server.Name);

        // Sensitive values are not stored: the worker gets them from this process only.
        vault.Set(run.Id, inputs);
        queue.Enqueue(run.Id);
        return run.ToResponse();
    }

    public async Task<Result<IReadOnlyList<RunResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        return Result.Ok<IReadOnlyList<RunResponse>>((await runs.ListAsync(workspaceId, ListLimit, ct)).Select(r => r.ToResponse()).ToList());
    }

    public async Task<Result<RunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        var run = await runs.FindAsync(workspaceId, runId, ct);
        if (run is null) return RunErrors.NotFound(runId);
        var steps = await runs.ListStepsAsync(workspaceId, runId, ct);
        return new RunDetailResponse(run.ToResponse(), steps.Select(s => s.ToResponse()).ToList(), run.ProfileYaml);
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await runs.FindAsync(workspaceId, runId, ct) is null) return RunErrors.NotFound(runId);
        var chunks = await runs.ListLogsAsync(workspaceId, runId, afterSeq, ct);
        var lines = chunks.SelectMany(c => c.Content.Split('\n').Select((text, i) => new RunLogLine(c.SeqFrom + i, c.StepId, text)))
            .Where(l => l.Seq > afterSeq)
            .ToList();
        return Result.Ok<IReadOnlyList<RunLogLine>>(lines);
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await runs.FindAsync(workspaceId, runId, ct) is null) return RunErrors.NotFound(runId);
        return Result.Ok(buffer.After(runId, afterSeq));
    }

    public async Task<Result<RunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        // Compare-and-swap first: a run the worker claims at the same moment is never "cancelled" while it executes.
        if (await runs.TryCancelQueuedAsync(workspaceId, runId, Now, ct))
        {
            vault.Remove(runId);
            var cancelled = (await runs.FindAsync(workspaceId, runId, ct))!.ToResponse();
            await events.StatusAsync(runId, cancelled);
            return cancelled;
        }

        var run = await runs.FindAsync(workspaceId, runId, ct);
        if (run is null) return RunErrors.NotFound(runId);
        // Running here: the worker stops the current command and records "cancelled".
        if (run.Status == DomainStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return RunErrors.NotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }
}

/// <summary>
/// Inputs of queued runs, unmasked, kept in memory only (sensitive values are never stored). After a restart a queued
/// run without them is rebuilt from its stored inputs; if a sensitive one is missing, the run fails with a clear message.
/// Singleton; not a use case (no *Service suffix), registered explicitly.
/// </summary>
public sealed class RunInputVault
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, IReadOnlyDictionary<string, string>> _inputs = new();

    public void Set(Guid runId, IReadOnlyDictionary<string, string> inputs) => _inputs[runId] = inputs;

    public IReadOnlyDictionary<string, string>? Take(Guid runId) => _inputs.TryRemove(runId, out var inputs) ? inputs : null;

    public void Remove(Guid runId) => _inputs.TryRemove(runId, out _);
}

using TimeOps.Application.Features.Profiles;
using System.Text.Json;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Profiles;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Runs;

public sealed class RunService(
    IRunRepository runs,
    IServerRepository servers,
    IAppRepository apps,
    IDockerAppRepository dockerApps,
    IWorkspaceRepository workspaces,
    IProfileRepository profiles,
    IProfileTemplateSource templates,
    IRunQueue queue,
    IRunCancellation cancellation,
    IRunLogBuffer buffer,
    IRunEvents events,
    RunInputVault vault,
    IValidator<StartRunRequest> validator,
    IValidator<RunListRequest> listValidator,
    IValidator<DeleteRunsRequest> deleteManyValidator,
    TimeProvider time) : IRunService
{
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
        if (await apps.HasActiveRunForServerAsync(workspaceId, serverId, ct)) return RunErrors.ClusterBusy(server.Name);
        if (await dockerApps.HasActiveRunForServerAsync(workspaceId, serverId, ct)) return RunErrors.DockerBusy(server.Name);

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

    public async Task<Result<PagedResponse<RunResponse>>> ListAsync(Guid workspaceId, RunListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? RunListRequest.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        // No sortBy: newest first. A sortBy without sortDesc: ascending.
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy.Trim();
        var filter = new RunFilter(request.ParsedStatus?.ToDomain(), request.CheckMode, search, sortBy, request.SortDesc ?? sortBy is null);
        var (items, total) = await runs.ListAsync(workspaceId, filter, (page - 1) * pageSize, pageSize, ct);
        return new PagedResponse<RunResponse>(items.Select(r => r.ToResponse()).ToList(), total, page, pageSize);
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

    public Task<Result> DeleteAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        DeleteRunsAsync(workspaceId, [runId], ct);

    public async Task<Result> DeleteManyAsync(Guid workspaceId, DeleteRunsRequest request, CancellationToken ct)
    {
        var validation = await deleteManyValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        return await DeleteRunsAsync(workspaceId, request.Ids.Distinct().ToList(), ct);
    }

    /// <summary>One save; steps and logs go by cascade. A finished run never becomes active again, so the check holds.</summary>
    private async Task<Result> DeleteRunsAsync(Guid workspaceId, IReadOnlyList<Guid> runIds, CancellationToken ct)
    {
        var found = new List<ProvisionRun>();
        foreach (var runId in runIds)
        {
            var run = await runs.FindAsync(workspaceId, runId, ct);
            if (run is null) return RunErrors.NotFound(runId);
            if (run.IsActive) return RunErrors.Active(runId);
            found.Add(run);
        }
        foreach (var run in found) runs.Delete(run);
        await runs.SaveChangesAsync(ct);
        return Result.Ok();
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

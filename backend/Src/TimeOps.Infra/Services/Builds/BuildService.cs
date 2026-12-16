using System.Text;
using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DomainKind = TimeOps.Domains.Entities.BuildSourceKind;
using DomainMethod = TimeOps.Domains.Entities.BuildMethod;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Builds;

/// <summary>
/// Builds of a workspace. Reaches other features only through the ports (<see cref="IBuildSources"/>, <see cref="IBuildHosts"/>);
/// one active build per Docker host (filtered unique index).
/// </summary>
public sealed class BuildService(
    IBuildRunRepository builds,
    IWorkspaceRepository workspaces,
    IBuildSources sources,
    IBuildHosts hosts,
    IBuildRunQueue queue,
    IRunCancellation cancellation,
    IRunLogBuffer buffer,
    IBuildEvents events,
    IOptions<BuildsOptions> options,
    IValidator<StartBuildRequest> startValidator,
    IValidator<BuildRunListRequest> listValidator,
    IWorkspaceAccessService access,
    TimeProvider time) : IBuildService
{
    private const string FallbackImageName = "build";
    private const char NameSeparator = '-';
    private const char LineSeparator = '\n';

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<BuildRunResponse>> StartAsync(Guid workspaceId, StartBuildRequest request, string triggeredBy, CancellationToken ct)
    {
        var validation = await startValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var kind = request.SourceKind.ToDomain();
        if (kind == DomainKind.Path && options.Value.PathRoots.Count == 0) return BuildErrors.PathNotAllowed;
        // A directory of the TimeOps machine is a new source, like adding a repository.
        if (kind == DomainKind.Path && await access.RequireAsync(workspaceId, Permissions.Repositories.Edit, ct) is { IsFailed: true } denied) return denied;
        BuildSource source = kind == DomainKind.Repository
            ? new BuildSource.Repository(request.RepositoryId!.Value, string.IsNullOrEmpty(request.Revision) ? App.DefaultSourceRevision : request.Revision)
            : new BuildSource.Path(request.SourcePath!);
        var sourceInfo = await sources.FindAsync(workspaceId, source, ct);
        if (sourceInfo is null) return kind == DomainKind.Repository ? BuildErrors.RepositoryNotFound(request.RepositoryId!.Value) : BuildErrors.PathNotAllowed;

        var inputs = new BuildRunInputs(
            kind,
            request.BuildMethod?.ToDomain() ?? DomainMethod.Dockerfile,
            (source as BuildSource.Repository)?.RepositoryId,
            kind == DomainKind.Repository ? Clip(sourceInfo.Name, BuildRun.NameMaxLength) : null,
            (source as BuildSource.Repository)?.Revision,
            (source as BuildSource.Path)?.Directory,
            request.DockerHostId,
            string.Empty,
            string.IsNullOrEmpty(request.DockerfilePath) ? BuildRun.DefaultDockerfile : request.DockerfilePath,
            string.IsNullOrEmpty(request.ContextPath) ? BuildRun.RootContext : request.ContextPath,
            string.IsNullOrEmpty(request.ImageName) ? ImageNameFrom(sourceInfo.Name) : request.ImageName,
            string.IsNullOrEmpty(request.ImageTag) ? null : request.ImageTag,
            request.NoCache ?? false,
            request.TimeoutSeconds ?? BuildRun.DefaultTimeoutSeconds);
        return await QueueAsync(workspaceId, inputs, triggeredBy, null, ct);
    }

    public async Task<Result<BuildRunResponse>> RebuildAsync(Guid workspaceId, Guid runId, string triggeredBy, CancellationToken ct)
    {
        var previous = await builds.FindAsync(workspaceId, runId, ct);
        if (previous is null) return BuildErrors.NotFound(runId);
        var inputs = previous.Inputs();
        if (inputs.SourceKind == DomainKind.Path && options.Value.PathRoots.Count == 0) return BuildErrors.PathNotAllowed;
        var sourceInfo = await sources.FindAsync(workspaceId, previous.Source(), ct);
        if (sourceInfo is null)
            return inputs.SourceKind == DomainKind.Repository ? BuildErrors.RepositoryNotFound(inputs.RepositoryId!.Value) : BuildErrors.PathNotAllowed;
        if (inputs.SourceKind == DomainKind.Repository) inputs = inputs with { RepositoryName = Clip(sourceInfo.Name, BuildRun.NameMaxLength) };
        return await QueueAsync(workspaceId, inputs, triggeredBy, previous.Id, ct);
    }

    private async Task<Result<BuildRunResponse>> QueueAsync(Guid workspaceId, BuildRunInputs inputs, string triggeredBy, Guid? rebuildOfId,
        CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, inputs.DockerHostId, ct);
        if (host is null) return BuildErrors.HostNotFound(inputs.DockerHostId);
        inputs = inputs with { DockerHostName = Clip(host.Name, BuildRun.NameMaxLength) };
        if (await builds.FindActiveOnHostAsync(workspaceId, inputs.DockerHostId, ct) is { } active) return BuildErrors.HostBusy(host.Name, active.ImageName);

        var run = new BuildRun(workspaceId, inputs, triggeredBy, Now, rebuildOfId);
        if (!await builds.TryAddAsync(run, ct))
        {
            var winner = await builds.FindActiveOnHostAsync(workspaceId, inputs.DockerHostId, ct);
            return BuildErrors.HostBusy(host.Name, winner?.ImageName ?? inputs.ImageName);
        }
        queue.Enqueue(run.Id);
        return run.ToResponse();
    }

    public async Task<Result<PagedResponse<BuildRunResponse>>> ListAsync(Guid workspaceId, BuildRunListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var filter = new BuildRunFilter(request.RepositoryId, request.DockerHostId, request.ParsedStatus?.ToDomain(), sortBy, request.SortDesc ?? sortBy is null);
        var (items, total) = await builds.ListAsync(workspaceId, filter, (page - 1) * pageSize, pageSize, ct);
        return new PagedResponse<BuildRunResponse>(items.Select(r => r.ToResponse()).ToList(), total, page, pageSize);
    }

    public async Task<Result<BuildRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        var run = await builds.FindAsync(workspaceId, runId, ct);
        if (run is null) return BuildErrors.NotFound(runId);
        return new BuildRunDetailResponse(run.ToResponse(), Apps.AppRunRecords.ReadSteps(run.StepsJson));
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await builds.FindAsync(workspaceId, runId, ct) is null) return BuildErrors.NotFound(runId);
        var chunks = await builds.ListLogsAsync(workspaceId, runId, afterSeq, ct);
        var lines = new List<RunLogLine>();
        foreach (var chunk in chunks)
        {
            var seq = chunk.SeqFrom;
            foreach (var text in chunk.Content.Split(LineSeparator))
            {
                if (seq > afterSeq) lines.Add(new RunLogLine(seq, chunk.StepId, text));
                seq++;
            }
        }
        return lines;
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await builds.FindAsync(workspaceId, runId, ct) is null) return BuildErrors.NotFound(runId);
        return Result.Ok(buffer.After(runId, afterSeq));
    }

    public async Task<Result<BuildRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        if (await builds.TryCancelQueuedAsync(workspaceId, runId, Now, ct))
        {
            var cancelled = (await builds.FindAsync(workspaceId, runId, ct))!.ToResponse();
            await events.StatusAsync(runId, cancelled);
            return cancelled;
        }

        var run = await builds.FindAsync(workspaceId, runId, ct);
        if (run is null) return BuildErrors.NotFound(runId);
        // Running here: the worker stops the build (TERM to docker on the host) and records "cancelled".
        if (run.Status == DomainStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return BuildErrors.NotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }

    public BuildOptionsResponse GetOptions() => new(options.Value.PathRoots.Count > 0, [.. options.Value.PathRoots]);

    /// <summary>A repository or directory name as an image name: lower case, runs of other characters as one '-'.</summary>
    internal static string ImageNameFrom(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != NameSeparator) builder.Append(NameSeparator);
        }
        var result = builder.ToString().Trim(NameSeparator);
        if (result.Length > BuildRun.ImageNameMaxLength) result = result[..BuildRun.ImageNameMaxLength].Trim(NameSeparator);
        return result.Length == 0 ? FallbackImageName : result;
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}

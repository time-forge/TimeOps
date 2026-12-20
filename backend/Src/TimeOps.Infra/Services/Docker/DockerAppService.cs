using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Services;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerAppService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IServerRepository servers,
    IWorkspaceRepository workspaces,
    DockerHostSessions sessions,
    ISecretProtector secrets,
    IVariableGroupRepository variableGroups,
    IWorkspaceSecretRepository workspaceSecrets,
    IWorkspaceVariableRepository workspaceVariables,
    ISecretResolutionService resolution,
    IVariableResolutionService variableResolution,
    IAuditService audit,
    IAppHealthService health,
    DockerTemplateCatalog templates,
    IValidator<CreateDockerAppRequest> createValidator,
    IValidator<UpdateDockerAppRequest> updateValidator,
    IValidator<DockerAppListRequest> listValidator,
    IDockerAppRunService runs,
    IEnvironmentRepository environments,
    IWorkspaceAccessService access,
    ILogger<DockerAppService> logger,
    TimeProvider time) : IDockerAppService
{
    private static readonly TimeSpan HealthReportTimeout = TimeSpan.FromSeconds(10);
    /// <summary>Delete with uninstall: how often the uninstall run's status is read, and the wait on top of the app's timeout.</summary>
    private static readonly TimeSpan UninstallPollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan UninstallWaitMargin = TimeSpan.FromSeconds(60);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<PagedResponse<DockerAppSummaryResponse>>> ListAsync(Guid workspaceId, DockerAppListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var (items, total) = await apps.ListAsync(workspaceId,
            new DockerAppFilter(request.DockerHostId, search, sortBy, request.SortDesc ?? false, request.EnvironmentId), (page - 1) * pageSize, pageSize, ct);
        var names = (await hosts.ListAsync(workspaceId, ct)).ToDictionary(h => h.Id, h => h.Name);
        var lastRuns = (await apps.ListRunsByIdsAsync(workspaceId, [.. items.Where(a => a.LastRunId is not null).Select(a => a.LastRunId!.Value)], ct))
            .ToDictionary(r => r.Id);
        var labels = (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id);
        return new PagedResponse<DockerAppSummaryResponse>(
            items.Select(a => a.ToSummary(names.GetValueOrDefault(a.DockerHostId), a.LastRunId is { } id ? lastRuns.GetValueOrDefault(id) : null,
                    a.EnvironmentId is { } environmentId ? labels.GetValueOrDefault(environmentId) : null))
                .ToList(),
            total, page, pageSize);
    }

    public async Task<Result<DockerAppResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        return await ResponseAsync(app, ct);
    }

    public async Task<Result<DockerAppResponse>> CreateAsync(Guid workspaceId, CreateDockerAppRequest request, string actor, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, request.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(request.DockerHostId);
        // The compose project install.sh runs TimeOps in: a user application of that name would take it over.
        if (request.Name == InstanceDomain.AppName) return DockerAppErrors.NameReserved(request.Name);
        if (await apps.NameExistsAsync(workspaceId, host.Id, request.Name, ct)) return DockerAppErrors.NameTaken(request.Name, host.Name);
        var placed = await PlaceAsync(workspaceId, request.EnvironmentId, host, ct);
        if (placed.IsFailed) return placed;

        // No groups = the default group, whose id is the workspace id.
        var groupIds = request.VariableGroupIds ?? [workspaceId];
        if (request.Template is null && HasLimit(request.Limits)) return DockerAppErrors.LimitsTemplateOnly;
        Rendered? rendered = null;
        if (request.Template is { } templateName)
        {
            var template = templates.Find(templateName);
            // System templates (the proxy) are created by their own use case only.
            if (template is null || template.Category == DockerProxy.SystemCategory) return DockerAppErrors.TemplateUnknown(templateName);
            var render = Render(workspaceId, template, request.Inputs, request.SecretInputs, new Dictionary<string, string>(),
                new Dictionary<string, string>(), request.Limits ?? NoLimits);
            if (render.IsFailed) return render.ToResult<DockerAppResponse>();
            rendered = render.Value;
        }
        var compose = rendered?.Compose ?? request.Compose!;
        var refs = await ReferencesAsync(workspaceId, groupIds, compose, ct);
        if (refs.IsFailed) return refs.ToResult<DockerAppResponse>();

        var app = new DockerApp(workspaceId, host.Id, request.Name, secrets.ProtectCompose(workspaceId, compose),
            request.TimeoutSeconds ?? DockerApp.DefaultTimeoutSeconds, actor, Now, composeProject: DockerApp.NewComposeProject(request.Name));
        app.SetVariableGroups(groupIds);
        app.SetSecretRefs(refs.Value.Secrets);
        app.SetVariableRefs(refs.Value.Variables);
        app.SetEnvironment(request.EnvironmentId);
        rendered?.Apply(app);
        await apps.AddAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, host, compose, ct);
    }

    public async Task<Result<DockerAppResponse>> UpdateAsync(Guid workspaceId, Guid appId, UpdateDockerAppRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role == DockerAppRole.Instance) return DockerAppErrors.System(app.Name);
        // Taking it out of a protected environment would lift the protection.
        if (app.EnvironmentId != request.EnvironmentId
            && await access.RequireEnvironmentAsync(workspaceId, app.EnvironmentId, ct) is { IsFailed: true } denied) return denied;
        // Form and compose file never disagree: a template application changes its inputs, a compose one its file.
        if (app.Template is not null != (request.Inputs is not null) || app.Template is not null && request.Compose is not null)
            return DockerAppErrors.TemplateMismatch(app.Template is not null);
        if (app.Template is null && HasLimit(request.Limits)) return DockerAppErrors.LimitsTemplateOnly;
        if (app.Role != DockerAppRole.App && request.EnvironmentId is not null) return DockerAppErrors.SystemEnvironment(app.Name);
        if (app.Role == DockerAppRole.App)
        {
            var host = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
            if (host is null) return DockerHostErrors.NotFound(app.DockerHostId);
            var placed = await PlaceAsync(workspaceId, request.EnvironmentId, host, ct);
            if (placed.IsFailed) return placed;
        }

        var groupIds = request.VariableGroupIds ?? app.VariableGroupIds();
        Rendered? rendered = null;
        if (app.Template is { } templateName)
        {
            var template = templates.Find(templateName);
            if (template is null) return DockerAppErrors.TemplateUnknown(templateName);
            var stored = RevealTemplateValues(workspaceId, app.TemplateValuesCiphertext);
            var render = Render(workspaceId, template, request.Inputs, request.SecretInputs, DockerMappings.ReadMap(app.TemplateSecretsJson),
                stored, request.Limits ?? app.Limits());
            if (render.IsFailed) return render.ToResult<DockerAppResponse>();
            rendered = render.Value;
        }
        var compose = rendered?.Compose ?? request.Compose!;
        var refs = await ReferencesAsync(workspaceId, groupIds, compose, ct);
        if (refs.IsFailed) return refs.ToResult<DockerAppResponse>();
        app.Update(secrets.ProtectCompose(workspaceId, compose), request.TimeoutSeconds ?? app.TimeoutSeconds, actor, Now);
        app.SetVariableGroups(groupIds);
        app.SetSecretRefs(refs.Value.Secrets);
        app.SetVariableRefs(refs.Value.Variables);
        app.SetEnvironment(request.EnvironmentId);
        rendered?.Apply(app);
        await apps.SaveChangesAsync(ct);
        return await ResponseAsync(app, ct);
    }

    /// <summary>
    /// The environment exists in the workspace and the Docker host's <c>only</c> rules allow it (null = none), like
    /// Kubernetes applications. Checked on every save, never when a rule changes.
    /// </summary>
    private async Task<Result> PlaceAsync(Guid workspaceId, Guid? environmentId, DockerHost host, CancellationToken ct)
    {
        var all = await environments.ListAsync(workspaceId, ct);
        var environment = environmentId is { } id ? all.FirstOrDefault(e => e.Id == id) : null;
        if (environmentId is { } missing && environment is null) return EnvironmentErrors.NotFound(missing);
        var match = EnvironmentPlacement.MatchDockerHost(all, host.Id);
        return match.Allows(environmentId) ? Result.Ok()
            : EnvironmentErrors.NotAllowedOnDockerHost(environment?.Name, host.Name, all.Where(e => match.AllowedIds.Contains(e.Id)).Select(e => e.Name));
    }

    private static readonly DockerResourceLimits NoLimits = new(null, null);

    private static bool HasLimit(DockerResourceLimits? limits) =>
        limits is { MemoryLimitMib: not null } or { CpuLimitMillicores: not null } or { MemoryReservationMib: not null }
            or { MemorySwapMib: not null } or { CpuShares: not null } or { Cpuset: not null };

    /// <summary>A template's compose file and what the application stores of its inputs and limits.</summary>
    private sealed record Rendered(DockerTemplate Template, string Compose, string InputsJson, string SecretsJson, string? ValuesCiphertext,
        DockerResourceLimits Limits)
    {
        public void Apply(DockerApp app)
        {
            app.SetTemplate(Template.Name, Template.Version, InputsJson, SecretsJson, ValuesCiphertext);
            app.SetLimits(Limits.MemoryLimitMib, Limits.CpuLimitMillicores, Limits.MemoryReservationMib, Limits.MemorySwapMib, Limits.CpuShares,
                Limits.Cpuset);
        }
    }

    /// <summary>
    /// Checks the inputs and renders the compose file. Each secret input is either a reference (<c>${{ secrets.NAME }}</c>,
    /// a workspace secret resolved by every run) or a value stored encrypted on the application (typed, or generated when
    /// empty on create; a required input is never generated, so empty on create is refused); empty on edit keeps what the
    /// input had.
    /// </summary>
    /// <param name="references">The application's secret inputs that reference a workspace secret (input → secret name).</param>
    /// <param name="stored">The application's stored secret input values (input → value); null when they do not decrypt.</param>
    private Result<Rendered> Render(Guid workspaceId, DockerTemplate template, IReadOnlyDictionary<string, string?>? inputs,
        IReadOnlyDictionary<string, string?>? secretInputs, IReadOnlyDictionary<string, string> references, IReadOnlyDictionary<string, string>? stored,
        DockerResourceLimits limits)
    {
        var (values, problems) = DockerTemplateRenderer.Check(template, inputs ?? new Dictionary<string, string?>());
        var given = secretInputs ?? new Dictionary<string, string?>();
        // Unreadable stored values are reported below, never as missing.
        IReadOnlyCollection<string> hasValue = stored is null ? [.. template.Inputs.Select(i => i.Name)] : [.. references.Keys, .. stored.Keys];
        var all = problems.Concat(DockerTemplateRenderer.SecretProblems(template, given))
            .Concat(DockerTemplateRenderer.MissingRequiredSecrets(template, given, hasValue)).DistinctBy(p => p.Key)
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (all.Count > 0) return DockerAppErrors.TemplateInputInvalid(all);

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var secretValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var input in template.Inputs.Where(i => i.Type == TemplateInputType.Secret))
        {
            var value = given.GetValueOrDefault(input.Name);
            if (string.IsNullOrEmpty(value))
            {
                if (references.TryGetValue(input.Name, out var kept)) names[input.Name] = kept;
                // Unreadable stored values are never replaced silently (a new password would lock the data out).
                else if (stored is null) return DockerAppErrors.TemplateInputUnreadable(input.Name);
                else secretValues[input.Name] = stored.GetValueOrDefault(input.Name) ?? DockerTemplateRenderer.Generate(input);
            }
            else if (DockerTemplateRenderer.ReferencedSecret(value) is { } secret) names[input.Name] = secret;
            else secretValues[input.Name] = value;
        }
        var ciphertext = secretValues.Count == 0
            ? null
            : secrets.EncryptJson(secretValues, new SecretScope(workspaceId, SecretPurposes.DockerTemplateValues));
        return new Rendered(template, DockerTemplateRenderer.Render(template, values, names, secretValues.Keys, limits), DockerMappings.WriteMap(values),
            DockerMappings.WriteMap(names), ciphertext, limits);
    }

    /// <summary>The stored secret input values; null when they do not decrypt (the encryption keys changed), empty when none.</summary>
    private IReadOnlyDictionary<string, string>? RevealTemplateValues(Guid workspaceId, string? ciphertext) =>
        secrets.RevealTemplateValues(workspaceId, ciphertext);

    public async Task<Result<DockerAppResponse>> RefreshAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null)
        {
            await health.RemoveAsync(workspaceId, AppHealthKind.DockerApplication, appId, ct); // deleted: nothing left to watch
            return DockerAppErrors.NotFound(appId);
        }
        var host = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
        if (host is null)
        {
            await ReportAsync(DockerAppHealth.FromError(workspaceId, app.Id, app.DockerHostId, DockerHostErrors.NotFound(app.DockerHostId)));
            return DockerHostErrors.NotFound(app.DockerHostId);
        }
        IReadOnlyList<ContainerInfo> containers;
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            containers = await session.Client.PsAsync(new ComposeProject(app.ComposeProject), ct);
            var details = await DockerContainerDetailsReader.ReadAsync(session.Client, containers, logger, ct);
            app.RecordContainers(DockerMappings.WriteContainers(containers, details), Now);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            var unreachable = DockerHostErrors.Unreachable(host.Name, error.Message);
            await ReportAsync(DockerAppHealth.FromError(workspaceId, app.Id, app.DockerHostId, unreachable));
            return unreachable;
        }
        await apps.SaveChangesAsync(ct);
        await ReportAsync(DockerAppHealth.FromContainers(workspaceId, app.Id, app.DockerHostId, app.Deployed, containers));
        return await ResponseAsync(app, host, secrets.RevealCompose(workspaceId, app.ComposeCiphertext), ct);
    }

    public async Task<Result<DockerTemplateValueResponse>> RevealTemplateValueAsync(Guid workspaceId, Guid appId, string input, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var values = secrets.RevealTemplateValues(workspaceId, app.TemplateValuesCiphertext);
        if (values is null) return DockerAppErrors.TemplateValuesUnreadable(app.Name);
        if (!values.TryGetValue(input, out var value)) return DockerAppErrors.TemplateValueNotFound(app.Name, input);
        // Recorded before the value leaves the Api (.claude/rules/backend.md "Audit log").
        await audit.RecordAsync(new AuditEntry(workspaceId, AuditCategory.Application, AuditActions.SecretReveal, AuditOutcome.Succeeded,
            AuditTargetType, app.Id.ToString(), app.Name, null, new Dictionary<string, object?> { [InputDetail] = input }), ct);
        return new DockerTemplateValueResponse(input, value);
    }

    private const string AuditTargetType = "DockerApplication";
    private const string InputDetail = "input";

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid appId, DeleteDockerAppOptions options, string actor, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role == DockerAppRole.Instance) return DockerAppErrors.System(app.Name);
        // A run in progress would finish against a deleted application and leave its containers unmanaged.
        if (await apps.HasActiveRunAsync(workspaceId, appId, ct)) return DockerAppErrors.RunActive(app.Name);
        if (options.Uninstall && app.OnHost)
        {
            // The same uninstall run as the Uninstall button (host lock, routes, log, protected environment), awaited here;
            // never a delete before it succeeded.
            var uninstalled = await UninstallAndWaitAsync(app, options.ConfirmEnvironment, actor, ct);
            if (uninstalled.IsFailed) return uninstalled;
            // The worker changed the application in its own context: read it again.
            app = await apps.FindFreshAsync(workspaceId, appId, ct);
            if (app is null) return Result.Ok();
        }
        // Containers left by a failed first apply count as deployed: deleting would leave them unmanaged.
        if (app.OnHost && !options.Forget) return DockerAppErrors.Deployed(app.Name);
        // The proxy goes last: routed applications would lose their domains silently.
        if (app.Role == DockerAppRole.Proxy && await apps.HostHasDomainsAsync(workspaceId, app.DockerHostId, app.Id, ct))
            return DockerProxyErrors.InUse((await hosts.FindAsync(workspaceId, app.DockerHostId, ct))?.Name ?? app.DockerHostId.ToString());
        if (options.DeleteVolumes)
        {
            // Before the row: a failure keeps the application, the only record of which volumes were its own.
            var removed = await DeleteVolumesAsync(app, ct);
            if (removed.IsFailed) return removed;
        }
        apps.Delete(app);
        await apps.SaveChangesAsync(ct);
        // app_health has no foreign key to the application: its row goes here (the delete is done, not cancelled).
        await health.RemoveAsync(workspaceId, AppHealthKind.DockerApplication, appId, CancellationToken.None);
        return Result.Ok();
    }

    /// <summary>
    /// Queues an uninstall run through <see cref="IDockerAppRunService.StartAsync"/> (exactly like the Uninstall button) and
    /// waits for its end by reading its status from the database. Any failure is an <see cref="AppError"/>: nothing here
    /// may throw into the delete. A client that disconnects stops the wait only; the run goes on.
    /// </summary>
    private async Task<Result> UninstallAndWaitAsync(DockerApp app, string? confirmEnvironment, string actor, CancellationToken ct)
    {
        Guid? runId = null;
        try
        {
            var started = await runs.StartAsync(app.WorkspaceId, app.Id, new StartDockerAppRunRequest(TimeOps.Contracts.Docker.DockerAppRunMode.Uninstall,
                ConfirmEnvironment: confirmEnvironment), actor, ct);
            if (started.IsFailed) return started.ToResult();
            runId = started.Value.Id;
            var deadline = time.GetUtcNow() + TimeSpan.FromSeconds(app.TimeoutSeconds) + UninstallWaitMargin;
            while (true)
            {
                switch (await apps.FindRunStatusAsync(app.WorkspaceId, runId.Value, ct))
                {
                    case RunStatus.Succeeded:
                        return Result.Ok();
                    case RunStatus.Failed or RunStatus.Cancelled or RunStatus.Interrupted or null:
                        return DockerAppErrors.UninstallFailed(app.Name, runId);
                }
                if (time.GetUtcNow() > deadline) return DockerAppErrors.UninstallStillRunning(app.Name, runId.Value);
                await Task.Delay(UninstallPollInterval, time, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Uninstall before deleting Docker application {App} failed", app.Name);
            return DockerAppErrors.UninstallFailed(app.Name, runId);
        }
    }

    /// <summary>
    /// Removes the volumes of the application's compose project through the Docker API, each audited after its removal.
    /// One already gone is skipped; one in use (a container still mounts it) stops with the containers that use it.
    /// </summary>
    private async Task<Result> DeleteVolumesAsync(DockerApp app, CancellationToken ct)
    {
        var host = await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(app.DockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            foreach (var volume in await api.ListVolumesAsync(app.ComposeProject, ct))
            {
                switch (await api.RemoveVolumeAsync(volume.Name, ct))
                {
                    case VolumeRemoval.NotFound:
                        continue;
                    case VolumeRemoval.InUse:
                        return DockerVolumeErrors.InUse(volume.Name, await api.ListVolumeUsersAsync(volume.Name, ct));
                }
                await audit.RecordAsync(DockerAudit.VolumeDelete(app.WorkspaceId, app.DockerHostId, volume.Name, app.ComposeProject), ct);
            }
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        return Result.Ok();
    }

    /// <summary>
    /// Every Refresh (page, background worker) records the application's health (spec 2026-12-05-app-health-monitoring-design,
    /// phase 2). Bounded and independent of the caller's token: it never fails a Refresh that already read the host.
    /// </summary>
    private async Task ReportAsync(AppHealthReport? report)
    {
        if (report is null) return;
        using var timeout = new CancellationTokenSource(HealthReportTimeout);
        try
        {
            await health.ReportAsync(report, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Too slow to record: the next check records it.
        }
    }

    /// <summary>Names the compose file references; the two kinds never fall back to each other.</summary>
    private sealed record References(IReadOnlyList<string> Secrets, IReadOnlyList<string> Variables);

    /// <summary>
    /// The groups exist and have no scopes (phase 2a), and every name the compose file references is held by one of them;
    /// the referenced names, or DOCKER_APP_SECRET_UNKNOWN / DOCKER_APP_VARIABLE_UNKNOWN with the closest name of those groups.
    /// </summary>
    private async Task<Result<References>> ReferencesAsync(Guid workspaceId, IReadOnlyList<Guid> groupIds, string compose,
        CancellationToken ct)
    {
        var groups = await variableGroups.ListByIdsAsync(workspaceId, groupIds, ct);
        var unknown = groupIds.Where(id => groups.All(g => g.Id != id)).ToList();
        if (unknown.Count > 0) return DockerAppErrors.VariableGroupUnknown(unknown);
        var scoped = groups.Where(g => g.Scopes.Count > 0).Select(g => g.Name).ToList();
        if (scoped.Count > 0) return DockerAppErrors.VariableGroupScoped(scoped);

        var refs = new References(DockerSecrets.Collect(compose), DockerSecrets.CollectVariables(compose));
        var secretsMissing = (await resolution.ResolveAsync(workspaceId, groupIds, refs.Secrets, ct)).Missing;
        if (secretsMissing.Count > 0)
        {
            var available = (await workspaceSecrets.ListByGroupsAsync(workspaceId, groupIds, ct)).Select(s => s.Name).Distinct().ToList();
            return DockerAppErrors.SecretUnknown(secretsMissing.Select(m => (m, AppSecretReferences.Suggest(m, available))));
        }
        var variablesMissing = (await variableResolution.ResolveAsync(workspaceId, groupIds, refs.Variables, ct)).Missing;
        if (variablesMissing.Count > 0)
        {
            var available = (await workspaceVariables.ListByGroupsAsync(workspaceId, groupIds, ct)).Select(v => v.Name).Distinct().ToList();
            return DockerAppErrors.VariableUnknown(variablesMissing.Select(m => (m, AppSecretReferences.Suggest(m, available))));
        }
        return refs;
    }

    private async Task<DockerAppResponse> ResponseAsync(DockerApp app, CancellationToken ct) =>
        await ResponseAsync(app, await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct), secrets.RevealCompose(app.WorkspaceId, app.ComposeCiphertext),
            ct);

    /// <param name="compose">The decrypted compose file; null when it does not decrypt.</param>
    private async Task<DockerAppResponse> ResponseAsync(DockerApp app, DockerHost? host, string? compose, CancellationToken ct)
    {
        var template = app.Template is { } name ? templates.Find(name) : null;
        // The server's address is only needed for a connection block.
        var server = template?.Connection is not null && host is not null ? await servers.FindAsync(app.WorkspaceId, host.ServerId, ct) : null;
        var lastRun = app.LastRunId is { } runId ? await apps.FindRunAsync(app.WorkspaceId, runId, ct) : null;
        var environment = app.EnvironmentId is { } environmentId ? await environments.FindAsync(app.WorkspaceId, environmentId, ct) : null;
        return app.ToResponse(host?.Name, compose, template, server?.Host, lastRun, environment, await VariablesChangedAsync(app, ct));
    }

    /// <summary>Deployed, and a referenced variable resolves to another value or group than the last successful apply used.</summary>
    private async Task<bool> VariablesChangedAsync(DockerApp app, CancellationToken ct)
    {
        var refs = app.VariableRefs();
        if (!app.Deployed || refs.Count == 0) return false; // a removed reference is a changed configuration already
        var last = await apps.FindLastSuccessfulApplyAsync(app.WorkspaceId, app.Id, ct);
        return VariableReferences.Changed(refs, last is not null, last?.VariableValuesJson,
            (await variableResolution.ResolveAsync(app.WorkspaceId, app.VariableGroupIds(), refs, ct)).AppliedAll());
    }
}

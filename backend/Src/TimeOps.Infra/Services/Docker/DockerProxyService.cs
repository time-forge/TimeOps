using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;
using DockerProxyStatus = TimeOps.Contracts.Docker.DockerProxyStatus;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerProxyService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    IDockerProxyLocator locator,
    IDockerAppRunService runs,
    DockerHostSessions sessions,
    IProxyRouteRenderer renderer,
    ISecretProtector secrets,
    IAuditService audit,
    DockerTemplateCatalog templates,
    IValidator<InstallDockerProxyRequest> installValidator,
    IValidator<SetDockerHostAddressesRequest> addressesValidator,
    TimeProvider time) : IDockerProxyService
{
    private const string AuditTargetType = "DockerHost";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<DockerProxyResponse>> GetAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        return await ResponseAsync(host, ct);
    }

    public async Task<Result<DockerProxyInstallResponse>> InstallAsync(Guid workspaceId, Guid hostId, InstallDockerProxyRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await installValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        var state = await locator.GetAsync(workspaceId, hostId, null, ct);
        if (state.Status != DockerProxyStatus.NotInstalled) return DockerProxyErrors.Exists(host.Name);
        var existing = state.AppId is { } id ? await apps.FindAsync(workspaceId, id, ct) : null;
        if (existing is null && await apps.NameExistsAsync(workspaceId, hostId, DockerProxy.Project, ct)) return DockerProxyErrors.Exists(host.Name);

        var template = templates.Find(DockerProxy.Template) ?? throw new InvalidOperationException("The proxy template is missing.");
        var inputs = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [DockerProxy.EmailInput] = request.AcmeEmail?.Trim(),
            [DockerProxy.CaServerInput] = request.Staging == true ? DockerProxy.StagingCa : DockerProxy.ProductionCa,
            [DockerProxy.VersionInput] = string.IsNullOrWhiteSpace(request.Version) ? null : request.Version.Trim(),
        };
        var (values, problems) = DockerTemplateRenderer.Check(template, inputs);
        if (problems.Count > 0) return DockerAppErrors.TemplateInputInvalid(problems);

        // The host must be free for a proxy: ports 80 / 443, and no compose project of that name TimeOps did not start.
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var used = await session.Client.PortUsersAsync(DockerProxy.Ports, ct);
            if (used.Count > 0) return DockerProxyErrors.PortsTaken(used.Select(u => $"{u.Port}: {u.Owner}"));
            await session.Client.EnsureOwnedAsync(new ComposeProject(DockerProxy.Project), ct);
            // Create dynamic/ as the login user before compose mounts it (a missing bind mount source becomes root's, and
            // the route sync could no longer write to it).
            await session.Client.WriteProxyFileAsync(new ComposeProject(DockerProxy.Project), DockerProxy.SharedFile, renderer.RenderShared(), ct);
            if (host.PublicIpv4 is null && host.PublicIpv6 is null)
            {
                var detected = await session.Client.PublicAddressesAsync(ct);
                host.SetPublicAddresses(detected.Ipv4, detected.Ipv6);
            }
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ForeignProject)
        {
            return DockerProxyErrors.Foreign(host.Name);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }

        var compose = DockerTemplateRenderer.Render(template, values, new Dictionary<string, string>(), []);
        var ciphertext = secrets.ProtectCompose(workspaceId, compose);
        var app = existing;
        if (app is null)
        {
            app = new DockerApp(workspaceId, hostId, DockerProxy.Project, ciphertext, DockerApp.DefaultTimeoutSeconds, actor, Now, DockerAppRole.Proxy);
            await apps.AddAsync(app, ct);
        }
        else
        {
            app.Update(ciphertext, app.TimeoutSeconds, actor, Now);
        }
        app.SetTemplate(template.Name, template.Version, DockerMappings.WriteMap(values), DockerApp.EmptyObject, null);
        await apps.SaveChangesAsync(ct);
        await audit.RecordAsync(new AuditEntry(workspaceId, AuditCategory.Docker, AuditActions.DockerProxyInstall, AuditOutcome.Succeeded,
            AuditTargetType, host.Id.ToString(), host.Name, null, null), ct);

        var run = await runs.StartAsync(workspaceId, app.Id, new StartDockerAppRunRequest(TimeOps.Contracts.Docker.DockerAppRunMode.Apply), actor, ct);
        if (run.IsFailed) return run.ToResult<DockerProxyInstallResponse>();
        return new DockerProxyInstallResponse(app.Id, run.Value.Id, await ResponseAsync(host, ct));
    }

    public async Task<Result<DockerProxyResponse>> DetectAddressesAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var detected = await session.Client.PublicAddressesAsync(ct);
            host.SetPublicAddresses(detected.Ipv4, detected.Ipv6);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
        await hosts.SaveChangesAsync(ct);
        return await ResponseAsync(host, ct);
    }

    public async Task<Result<DockerProxyResponse>> SetAddressesAsync(Guid workspaceId, Guid hostId, SetDockerHostAddressesRequest request,
        CancellationToken ct)
    {
        var validation = await addressesValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return DockerHostErrors.NotFound(hostId);
        host.SetPublicAddresses(request.PublicIpv4, request.PublicIpv6);
        await hosts.SaveChangesAsync(ct);
        return await ResponseAsync(host, ct);
    }

    private async Task<DockerProxyResponse> ResponseAsync(DockerHost host, CancellationToken ct)
    {
        var state = await locator.GetAsync(host.WorkspaceId, host.Id, null, ct);
        var proxy = state.AppId is not null ? await apps.FindProxyAsync(host.WorkspaceId, host.Id, ct) : null;
        var inputs = proxy is null ? new Dictionary<string, string>() : DockerMappings.ReadMap(proxy.InputsJson);
        var email = inputs.GetValueOrDefault(DockerProxy.EmailInput);
        return new DockerProxyResponse(host.Id, state.ToResponse(), string.IsNullOrEmpty(email) ? null : email,
            inputs.GetValueOrDefault(DockerProxy.CaServerInput) == DockerProxy.StagingCa, host.PublicIpv4, host.PublicIpv6,
            await apps.CountDomainsOnHostAsync(host.WorkspaceId, host.Id, ct));
    }
}

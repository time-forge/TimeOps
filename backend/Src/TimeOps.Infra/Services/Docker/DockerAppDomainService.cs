using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Outbox;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Domains of a Docker application (spec 2026-12-05-docker-domains-design). A save never touches the host: it stores the
/// domain (pending when the application is deployed) with a route sync outbox message for the host in the same save,
/// checks DNS (a warning only), audits, and wakes the outbox worker (docs/docker-route-sync.md).
/// </summary>
public sealed class DockerAppDomainService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IBaseDomainRepository baseDomains,
    IDockerProxyLocator locator,
    IDomainDnsChecker dns,
    IGeneratedDomainFactory generated,
    IOutbox outbox,
    IOutboxSignal signal,
    ISecretProtector secrets,
    IAuditService audit,
    DockerTemplateCatalog templates,
    IValidator<SaveDockerDomainRequest> validator,
    TimeProvider time) : IDockerAppDomainService
{
    public const int DefaultPort = 80;
    private const string AuditTargetType = "DockerApplicationDomain";
    private const string AppDetail = "application";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<DockerDomainListResponse>> ListAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        return await ListResponseAsync(app, ct);
    }

    public async Task<Result<DockerDomainResponse>> CreateAsync(Guid workspaceId, Guid appId, SaveDockerDomainRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role == DockerAppRole.Proxy) return DomainErrors.ProxyApp(app.Name);
        if (app.Role == DockerAppRole.Instance && (app.Domains.Count > 0 || !IsInstanceRoute(request))) return DockerAppErrors.System(app.Name);
        if (app.Domains.Count >= DockerApp.MaxDomains) return DomainErrors.Limit(DockerApp.MaxDomains);
        var checkedRequest = await CheckAsync(app, null, request, ct);
        if (checkedRequest.IsFailed) return checkedRequest.ToResult<DockerDomainResponse>();
        var (host, path, port) = checkedRequest.Value;

        var domain = app.AddDomain(host, path, request.StripPath ?? false, request.Service, port, request.Https ?? true, request.RedirectToId,
            generated: false, actor, Now, request.Hsts ?? false);
        return await SaveAsync(app, domain, AuditActions.DockerDomainCreate, ct);
    }

    public async Task<Result<DockerDomainResponse>> UpdateAsync(Guid workspaceId, Guid appId, Guid domainId, SaveDockerDomainRequest request,
        string actor, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role == DockerAppRole.Instance && !IsInstanceRoute(request)) return DockerAppErrors.System(app.Name);
        var domain = app.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null) return DomainErrors.NotFound(domainId);
        var checkedRequest = await CheckAsync(app, domain, request, ct);
        if (checkedRequest.IsFailed) return checkedRequest.ToResult<DockerDomainResponse>();
        var (host, path, port) = checkedRequest.Value;

        app.UpdateDomain(domain.Id, host, path, request.StripPath ?? false, request.Service, port, request.Https ?? true, request.RedirectToId, actor, Now,
            request.Hsts ?? false);
        return await SaveAsync(app, domain, AuditActions.DockerDomainUpdate, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid appId, Guid domainId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var domain = app.Domains.FirstOrDefault(d => d.Id == domainId);
        if (domain is null) return DomainErrors.NotFound(domainId);
        if (app.Domains.Any(d => d.RedirectToId == domainId)) return DomainErrors.RedirectInvalid(DomainErrors.RedirectTargetedReason);
        app.RemoveDomain(domainId);
        // No pending domain is left behind: the message is what removes the route (the app's last domain too).
        await EnqueueSyncAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        await audit.RecordAsync(Entry(app, domain, AuditActions.DockerDomainDelete), ct);
        signal.Notify();
        return Result.Ok();
    }

    public async Task<Result<DockerDomainResponse>> GenerateAsync(Guid workspaceId, Guid appId, bool test, string actor, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        if (app.Role == DockerAppRole.Proxy) return DomainErrors.ProxyApp(app.Name);
        if (app.Role == DockerAppRole.Instance) return DockerAppErrors.System(app.Name);
        if (app.Domains.Count >= DockerApp.MaxDomains) return DomainErrors.Limit(DockerApp.MaxDomains);
        var dockerHost = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
        if (dockerHost is null) return DockerHostErrors.NotFound(app.DockerHostId);
        // The host's default base domain gives a real name with HTTPS; without one (or for a test name), an sslip.io name (HTTP only).
        Hostname host;
        var fromBase = test ? null : await baseDomains.FindDefaultForHostAsync(workspaceId, app.DockerHostId, ct);
        if (fromBase is not null)
        {
            if (!fromBase.TryMakeHostname(app.Name, out host, out var problem)) return DomainErrors.Invalid(problem!);
        }
        else if (generated.Create(app.Name, new PublicAddresses(dockerHost.PublicIpv4, dockerHost.PublicIpv6)) is { } sslip) host = sslip;
        else return DomainErrors.NoPublicAddress(dockerHost.Name);

        var services = DockerDomainMappings.ComposeServices(secrets.RevealCompose(workspaceId, app.ComposeCiphertext));
        var template = app.Template is { } t ? templates.Find(t) : null;
        var service = MainServiceFirst(services, template).FirstOrDefault();
        if (service is null) return DomainErrors.ServiceUnknown("", services);
        var owner = await apps.FindDomainOwnerAsync(workspaceId, app.DockerHostId, host.Value, DockerAppDomain.RootPath, null, ct);
        if (owner is not null) return DomainErrors.Taken(host.Value, DockerAppDomain.RootPath, owner);
        var domain = app.AddDomain(host, DockerAppDomain.RootPath, false, service, DefaultPortFor(app, template, service), https: fromBase is not null,
            null, generated: fromBase is null, actor, Now);
        return await SaveAsync(app, domain, AuditActions.DockerDomainCreate, ct);
    }

    /// <summary>
    /// The instance application (TimeOps itself) has one domain, always to its own service and port at <c>/</c>
    /// (spec 2026-12-07-instance-domain-design); hostname, HTTPS and HSTS are the only choices.
    /// </summary>
    private static bool IsInstanceRoute(SaveDockerDomainRequest request) =>
        request.Service == InstanceDomain.Service && (request.Port ?? InstanceDomain.Port) == InstanceDomain.Port
        && (string.IsNullOrEmpty(request.Path) || request.Path == DockerAppDomain.RootPath) && request.StripPath != true && request.RedirectToId is null;

    public async Task<Result<DockerDomainListResponse>> SyncAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        app.MarkDomainsPending();
        await EnqueueSyncAsync(app, ct);
        await apps.SaveChangesAsync(ct);
        signal.Notify();
        return await ListResponseAsync(app, ct);
    }

    /// <summary>Hostname, path, service, redirect and uniqueness; the port (given or default).</summary>
    private async Task<Result<(Hostname Host, string Path, int Port)>> CheckAsync(DockerApp app, DockerAppDomain? current, SaveDockerDomainRequest request,
        CancellationToken ct)
    {
        if (!Hostname.TryParse(request.Hostname, out var host, out var problem)) return DomainErrors.Invalid(problem!);
        var path = request.Path ?? DockerAppDomain.RootPath;
        var services = DockerDomainMappings.ComposeServices(secrets.RevealCompose(app.WorkspaceId, app.ComposeCiphertext));
        if (!services.Contains(request.Service, StringComparer.Ordinal)) return DomainErrors.ServiceUnknown(request.Service, services);
        if (request.RedirectToId is { } targetId)
        {
            var target = app.Domains.FirstOrDefault(d => d.Id == targetId);
            if (target is null || target.Id == current?.Id) return DomainErrors.RedirectInvalid(DomainErrors.RedirectUnknownReason);
            if (target.RedirectToId is not null) return DomainErrors.RedirectInvalid(DomainErrors.RedirectChainReason);
            if (current is not null && app.Domains.Any(d => d.RedirectToId == current.Id))
                return DomainErrors.RedirectInvalid(DomainErrors.RedirectTargetedReason);
        }
        var owner = await apps.FindDomainOwnerAsync(app.WorkspaceId, app.DockerHostId, host.Value, path, current?.Id, ct);
        if (owner is not null) return DomainErrors.Taken(host.Value, path, owner);
        var template = app.Template is { } name ? templates.Find(name) : null;
        return (host, path, request.Port ?? DefaultPortFor(app, template, request.Service));
    }

    /// <summary>
    /// The template's web port for its service, else its connection port, else the first container port seen for the
    /// service, else 80.
    /// </summary>
    private static int DefaultPortFor(DockerApp app, DockerTemplate? template, string service)
    {
        if (template?.Web is { } web && web.Service == service) return web.Port;
        if (template?.Connection is { } connection && connection.Service == service) return connection.Port;
        return DockerMappings.ReadContainers(app.ContainersJson).Where(c => c.Service == service).SelectMany(c => c.Ports)
            .Select(p => (int?)p.ContainerPort).FirstOrDefault() ?? DefaultPort;
    }

    private async Task<Result<DockerDomainResponse>> SaveAsync(DockerApp app, DockerAppDomain domain, string action, CancellationToken ct)
    {
        var dockerHost = await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct);
        var result = await dns.CheckAsync(Hostname.Parse(domain.Hostname), new PublicAddresses(dockerHost?.PublicIpv4, dockerHost?.PublicIpv6), ct);
        domain.RecordDns(result.Status, DockerDomainMappings.WriteAddresses(result.Addresses), Now);
        await EnqueueSyncAsync(app, ct);
        // The unique index decides a race between two saves of the same hostname + path (the message is dropped with it).
        if (!await apps.TrySaveDomainsAsync(ct))
            return DomainErrors.Taken(domain.Hostname, domain.Path,
                await apps.FindDomainOwnerAsync(app.WorkspaceId, app.DockerHostId, domain.Hostname, domain.Path, domain.Id, ct) ?? app.Name);
        await audit.RecordAsync(Entry(app, domain, action), ct);
        signal.Notify();
        return domain.ToResponse(Now, await WarningsAsync(app, domain.Hostname, ct));
    }

    /// <summary>A route sync of the application's host, saved with the caller's change.</summary>
    private ValueTask EnqueueSyncAsync(DockerApp app, CancellationToken ct) =>
        outbox.EnqueueAsync(app.WorkspaceId, OutboxMessageTypes.DockerRouteSync, app.DockerHostId, ct);

    private async Task<IReadOnlyList<string>> WarningsAsync(DockerApp app, string hostname, CancellationToken ct)
    {
        var elsewhere = await apps.ListHostnameUsersElsewhereAsync(app.WorkspaceId, app.DockerHostId, hostname, ct);
        return elsewhere.Count == 0 ? [] : [DomainErrors.UsedElsewhereWarning(elsewhere)];
    }

    private static AuditEntry Entry(DockerApp app, DockerAppDomain domain, string action) =>
        new(app.WorkspaceId, AuditCategory.Docker, action, AuditOutcome.Succeeded, AuditTargetType, domain.Id.ToString(),
            domain.Hostname + (domain.Path == DockerAppDomain.RootPath ? "" : domain.Path), null,
            new Dictionary<string, object?> { [AppDetail] = app.Name });

    private async Task<DockerDomainListResponse> ListResponseAsync(DockerApp app, CancellationToken ct)
    {
        var dockerHost = await hosts.FindAsync(app.WorkspaceId, app.DockerHostId, ct);
        var proxy = await locator.GetAsync(app.WorkspaceId, app.DockerHostId, null, ct);
        var domains = new List<DockerDomainResponse>(app.Domains.Count);
        foreach (var domain in app.Domains.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id))
            domains.Add(domain.ToResponse(Now, await WarningsAsync(app, domain.Hostname, ct)));
        var services = DockerDomainMappings.ComposeServices(secrets.RevealCompose(app.WorkspaceId, app.ComposeCiphertext));
        var template = app.Template is { } t ? templates.Find(t) : null;
        return new DockerDomainListResponse(domains, MainServiceFirst(services, template), proxy.ToResponse(), dockerHost?.PublicIpv4,
            dockerHost?.PublicIpv6, DockerApp.MaxDomains, services.ToDictionary(s => s, s => DefaultPortFor(app, template, s)));
    }

    /// <summary>
    /// The compose services with the template's main one first (its web interface, else its connection): the service a new
    /// domain targets by default (generate, and the add form's first choice).
    /// </summary>
    private static IReadOnlyList<string> MainServiceFirst(IReadOnlyList<string> services, DockerTemplate? template) =>
        (template?.Web?.Service ?? template?.Connection?.Service) is { } main && services.Contains(main)
            ? [main, .. services.Where(s => s != main)]
            : services;
}

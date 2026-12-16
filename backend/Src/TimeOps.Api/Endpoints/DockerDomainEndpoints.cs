using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Domains of a Docker application (routed by the Docker host's proxy); state lives apart from the application's runs.</summary>
public sealed class DockerAppDomainEndpoints : IEndpoint
{
    public const string Group = DockerAppEndpoints.Group + DockerAppEndpoints.ById + "/domains";
    public const string Tag = "DockerAppDomains";
    public const string Root = "/";
    public const string ById = "/{domainId:guid}";
    public const string Generate = "/generate";
    public const string Sync = "/sync";
    public const string CheckAll = "/check";
    public const string CheckOne = ById + "/check";
    public const string DnsEntries = "/dns-entries";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetDockerAppDomains";
        public const string Create = "CreateDockerAppDomain";
        public const string Update = "UpdateDockerAppDomain";
        public const string Delete = "DeleteDockerAppDomain";
        public const string Generate = "GenerateDockerAppDomain";
        public const string Sync = "SyncDockerAppDomains";
        public const string CheckAll = "CheckDockerAppDomains";
        public const string CheckOne = "CheckDockerAppDomain";
        public const string DnsEntries = "GetDockerAppDnsEntries";
    }

    public void Map(RouteGroupBuilder group)
    {
        var domains = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        domains.MapGet(Root, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, appId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<DockerDomainListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        domains.MapPost(Root, async (Guid workspaceId, Guid appId, SaveDockerDomainRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerAppDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, appId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<DockerDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        domains.MapPut(ById, async (Guid workspaceId, Guid appId, Guid domainId, SaveDockerDomainRequest request, ClaimsPrincipal user,
                    HttpContext http, IDockerAppDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, appId, domainId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<DockerDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        domains.MapDelete(ById, async (Guid workspaceId, Guid appId, Guid domainId, HttpContext http, IDockerAppDomainService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, appId, domainId, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        domains.MapPost(Generate, async (Guid workspaceId, Guid appId, bool? test, ClaimsPrincipal user, HttpContext http,
                    IDockerAppDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GenerateAsync(workspaceId, appId, test ?? false, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Generate)
            .Produces<ApiResponse<DockerDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        domains.MapPost(Sync, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.SyncAsync(workspaceId, appId, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Sync)
            .Produces<ApiResponse<DockerDomainListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        domains.MapPost(CheckAll, async (Guid workspaceId, Guid appId, HttpContext http, IDomainCheckService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CheckAppAsync(workspaceId, appId, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.CheckAll)
            .Produces<ApiResponse<DockerDomainListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        domains.MapPost(CheckOne, async (Guid workspaceId, Guid appId, Guid domainId, HttpContext http, IDomainCheckService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CheckDomainAsync(workspaceId, appId, domainId, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.CheckOne)
            .Produces<ApiResponse<DockerDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        domains.MapGet(DnsEntries, async (Guid workspaceId, Guid appId, HttpContext http, IDomainCheckService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DnsEntriesAsync(workspaceId, appId, ct)))
            .WithName(Operations.DnsEntries)
            .Produces<ApiResponse<DnsEntriesResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}

/// <summary>A Docker host's proxy (Traefik system application) and public addresses.</summary>
public sealed class DockerProxyEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById;
    public const string Tag = "DockerProxy";
    public const string Proxy = "/proxy";
    public const string Addresses = "/public-addresses";
    public const string Detect = Addresses + "/detect";
    public const string CertificateAuthority = Proxy + "/certificate-authority";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Get = "GetDockerProxy";
        public const string Install = "InstallDockerProxy";
        public const string SetAddresses = "SetDockerHostAddresses";
        public const string DetectAddresses = "DetectDockerHostAddresses";
        public const string SetCa = "SetDockerProxyCertificateAuthority";
    }

    public void Map(RouteGroupBuilder group)
    {
        var host = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        host.MapGet(Proxy, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerProxyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, hostId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerProxyResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        host.MapPost(Proxy, async (Guid workspaceId, Guid hostId, InstallDockerProxyRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerProxyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.InstallAsync(workspaceId, hostId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Install)
            .Produces<ApiResponse<DockerProxyInstallResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        host.MapPut(CertificateAuthority, async (Guid workspaceId, Guid hostId, SetDockerProxyCaRequest request, ClaimsPrincipal user,
                    HttpContext http, IDockerProxyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.SetCaAsync(workspaceId, hostId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.SetCa)
            .Produces<ApiResponse<DockerProxyCaResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        host.MapPut(Addresses, async (Guid workspaceId, Guid hostId, SetDockerHostAddressesRequest request, HttpContext http,
                    IDockerProxyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.SetAddressesAsync(workspaceId, hostId, request, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.SetAddresses)
            .Produces<ApiResponse<DockerProxyResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        host.MapPost(Detect, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerProxyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DetectAddressesAsync(workspaceId, hostId, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.DetectAddresses)
            .Produces<ApiResponse<DockerProxyResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}

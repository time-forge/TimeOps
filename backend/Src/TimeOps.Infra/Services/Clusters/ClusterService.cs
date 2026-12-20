using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Clusters;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Kubernetes;
using TimeOps.Kubernetes.Connection;
using k8s;
using ClusterSource = TimeOps.Domains.Entities.ClusterSource;

namespace TimeOps.Infra.Services.Clusters;

public sealed class ClusterService(
    IClusterRepository clusters,
    IServerRepository servers,
    IWorkspaceRepository workspaces,
    IVariableGroupRepository variableGroups,
    IClusterConnector connector,
    ISecretProtector secrets,
    TimeProvider time,
    IValidator<CreateClusterFromServerRequest> createValidator,
    IValidator<ImportClusterRequest> importValidator,
    IValidator<ReplaceKubeconfigRequest> replaceValidator) : IClusterService
{
    private const string ApiUnreachablePrefix = "The Kubernetes API did not answer: ";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<ClusterResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var list = await clusters.ListAsync(workspaceId, ct);
        var result = new List<ClusterResponse>(list.Count);
        foreach (var cluster in list) result.Add(await ResponseAsync(cluster, ct));
        return result;
    }

    public async Task<Result<ClusterResponse>> GetAsync(Guid workspaceId, Guid clusterId, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        return await ResponseAsync(cluster, ct);
    }

    public async Task<Result<ClusterResponse>> CreateFromServerAsync(Guid workspaceId, CreateClusterFromServerRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var server = await servers.FindAsync(workspaceId, request.ServerId, ct);
        if (server is null) return ServerErrors.NotFound(request.ServerId);
        if (server.Status != ServerStatus.Ready) return ClusterErrors.ServerNotReady(server.Name);
        if (string.IsNullOrWhiteSpace(server.Facts?.K3sVersion)) return ClusterErrors.ServerNotK3s(server.Name);
        if (await clusters.IsServerInClusterAsync(workspaceId, server.Id, ct)) return ClusterErrors.ServerInUse(server.Name);
        var name = request.Name.Trim();
        if (await clusters.NameExistsAsync(workspaceId, name, null, ct)) return ClusterErrors.NameTaken(name);

        var cluster = new Cluster(workspaceId, name, server.Id, actor, Now);
        await clusters.AddAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);

        // First check right away so the list shows a real status; a failure is recorded, not returned.
        await CheckAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);
        return await ResponseAsync(cluster, ct);
    }

    public async Task<Result<ClusterResponse>> ImportAsync(Guid workspaceId, ImportClusterRequest request, string actor, CancellationToken ct)
    {
        var validation = await importValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var checkedConfig = Inspect(request.Kubeconfig, request.Context, request.ApiServer);
        if (checkedConfig.IsFailed) return checkedConfig.ToResult();
        var name = request.Name.Trim();
        if (await clusters.NameExistsAsync(workspaceId, name, null, ct)) return ClusterErrors.NameTaken(name);

        var (info, apiServer) = checkedConfig.Value;
        var cluster = Cluster.Import(workspaceId, name, Encrypt(workspaceId, request.Kubeconfig), apiServer, info.Context, info.InsecureTls, actor, Now);
        await clusters.AddAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);

        await CheckAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);
        return await ResponseAsync(cluster, ct);
    }

    public async Task<Result<ClusterResponse>> ReplaceKubeconfigAsync(Guid workspaceId, Guid clusterId, ReplaceKubeconfigRequest request, string actor,
        CancellationToken ct)
    {
        var validation = await replaceValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        if (cluster.Source != ClusterSource.Kubeconfig) return ClusterErrors.NotImported(cluster.Name);
        var checkedConfig = Inspect(request.Kubeconfig, request.Context, request.ApiServer);
        if (checkedConfig.IsFailed) return checkedConfig.ToResult();

        var (info, apiServer) = checkedConfig.Value;
        cluster.ReplaceKubeconfig(Encrypt(workspaceId, request.Kubeconfig), apiServer, info.Context, info.InsecureTls, actor, Now);
        await CheckAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);
        return await ResponseAsync(cluster, ct);
    }

    public async Task<Result<ClusterResponse>> RefreshCredentialsAsync(Guid workspaceId, Guid clusterId, string actor, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        if (cluster.Source != ClusterSource.Server) return ClusterErrors.NotFromServer(cluster.Name);
        try
        {
            await connector.StoreServerKubeconfigAsync(cluster, actor, ct);
        }
        catch (ClusterConnectException error)
        {
            cluster.RecordUnreachable(error.Message, Now);
            await clusters.SaveChangesAsync(ct);
            return ConnectError(error);
        }
        var checkError = await CheckAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);
        if (checkError is not null) return checkError;
        return await ResponseAsync(cluster, ct);
    }

    /// <summary>The kubeconfig is usable and its server reachable from here (a loopback server needs an API address).</summary>
    private static Result<(KubeconfigInfo Info, string? ApiServer)> Inspect(string kubeconfig, string? context, string? apiServer)
    {
        KubeconfigInfo info;
        try
        {
            info = KubeconfigInspector.Inspect(kubeconfig, context);
        }
        catch (KubeconfigInvalidException error)
        {
            return ClusterErrors.KubeconfigInvalid(error.Message);
        }
        var address = string.IsNullOrWhiteSpace(apiServer) ? null : apiServer.Trim();
        // Host and port only: a server URL can carry user:password@.
        if (info.IsLoopback && address is null) return ClusterErrors.ApiServerRequired(new Uri(info.Server).Authority);
        return (info, address);
    }

    private string Encrypt(Guid workspaceId, string kubeconfig) =>
        secrets.Encrypt(kubeconfig, new SecretScope(workspaceId, SecretPurposes.Kubeconfig));

    public async Task<Result<ClusterResponse>> TestAsync(Guid workspaceId, Guid clusterId, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        var error = await CheckAsync(cluster, ct);
        await clusters.SaveChangesAsync(ct);
        if (error is not null) return error;
        return await ResponseAsync(cluster, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, CancellationToken ct)
    {
        var cluster = await clusters.FindAsync(workspaceId, clusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(clusterId);
        if (await clusters.HasAppsAsync(workspaceId, clusterId, ct)) return ClusterErrors.HasApplications(cluster.Name);
        if (await variableGroups.ListNamesScopedToClusterAsync(workspaceId, clusterId, ct) is { Count: > 0 } groups)
            return ClusterErrors.UsedByVariableGroup(cluster.Name, groups);
        clusters.Delete(cluster);
        await clusters.SaveChangesAsync(ct);
        return Result.Ok();
    }

    /// <summary>Connects and reads the version; records the outcome on the cluster. Returns the error for callers that report it.</summary>
    private async Task<AppError?> CheckAsync(Cluster cluster, CancellationToken ct)
    {
        try
        {
            await using var session = await connector.OpenAsync(cluster, ct);
            var version = await session.ServerVersionAsync(ct);
            // Imported clusters have no TimeOps nodes: the API says how many there are.
            int? nodes = cluster.Source == ClusterSource.Kubeconfig ? await CountNodesAsync(session, ct) : null;
            cluster.RecordReachable(version, Now, nodes);
            return null;
        }
        catch (ClusterConnectException error)
        {
            cluster.RecordUnreachable(error.Message, Now);
            return ConnectError(error);
        }
        catch (Exception error) when (error is HttpRequestException or KubeApiException or k8s.Autorest.HttpOperationException
                                          or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var reason = ApiUnreachablePrefix + KubeConnectionErrors.Describe(error)
                + (cluster.Source == ClusterSource.Server ? KubeConnectionErrors.ServerClusterHint : "");
            cluster.RecordUnreachable(reason, Now);
            return ClusterErrors.Unreachable(reason);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            // Anything else (e.g. a client credential failure): the type only, the message could quote the kubeconfig.
            var reason = ApiUnreachablePrefix + error.GetType().Name;
            cluster.RecordUnreachable(reason, Now);
            return ClusterErrors.Unreachable(reason);
        }
    }

    private static AppError ConnectError(ClusterConnectException error) =>
        error.Failure == ClusterFailure.KubeconfigUnreadable
            ? ClusterErrors.KubeconfigUnreadable(error.Message)
            : ClusterErrors.Unreachable(error.Message);

    /// <summary>
    /// Node count from the API; null when the credentials are valid but may not list nodes (403, e.g. a namespaced
    /// token). It is also the credential check: /version can answer anonymously, so a 401 here fails the check.
    /// </summary>
    private static async Task<int?> CountNodesAsync(IClusterSession session, CancellationToken ct)
    {
        try
        {
            return (await session.Client.CoreV1.ListNodeAsync(cancellationToken: ct)).Items.Count;
        }
        catch (k8s.Autorest.HttpOperationException error) when (error.Response?.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            return null;
        }
    }

    private async Task<ClusterResponse> ResponseAsync(Cluster cluster, CancellationToken ct)
    {
        var nodes = new Dictionary<Guid, Server>();
        foreach (var node in cluster.Nodes)
            if (await servers.FindAsync(cluster.WorkspaceId, node.ServerId, ct) is { } server)
                nodes[server.Id] = server;
        return cluster.ToResponse(nodes, await clusters.CountAppsAsync(cluster.WorkspaceId, cluster.Id, ct));
    }
}

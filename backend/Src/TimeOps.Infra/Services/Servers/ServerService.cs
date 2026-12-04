using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Options;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Servers;

/// <summary>Server CRUD over repositories and <see cref="ServerSsh"/>; never AppDbContext.</summary>
public sealed class ServerService(
    IServerRepository servers,
    ICredentialRepository credentials,
    IClusterRepository clusters,
    IDockerHostRepository dockerHosts,
    IWorkspaceRepository workspaces,
    IWorkspaceKeyService workspaceKeys,
    ServerSsh ssh,
    IAuditService audit,
    IOptions<MonitoringOptions> options,
    TimeProvider time,
    IValidator<CreateServerRequest> createValidator,
    IValidator<UpdateServerRequest> updateValidator,
    IValidator<DeleteServersRequest> deleteManyValidator,
    IValidator<ServerListRequest> listValidator) : IServerService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<PagedResponse<ServerSummaryResponse>>> ListAsync(Guid workspaceId, ServerListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var (items, total) = await servers.ListAsync(workspaceId, new ServerFilter(request.ParsedStatus?.ToDomain(), search,
                NullIfEmpty(request.SortBy), request.SortDesc ?? false),
            (page - 1) * pageSize, pageSize, ct);
        var types = new Dictionary<Guid, AuthMethod>();
        foreach (var credentialId in items.Select(s => s.CredentialId).Distinct())
            types[credentialId] = (await credentials.FindAsync(workspaceId, credentialId, ct))!.ToAuthMethod();
        return new PagedResponse<ServerSummaryResponse>(items.Select(s => s.ToSummary(types[s.CredentialId])).ToList(), total, page, pageSize);
    }

    public async Task<Result<ServerDetailResponse>> GetAsync(Guid workspaceId, Guid serverId, CancellationToken ct)
    {
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);
        return await DetailAsync(server, ct);
    }

    public async Task<Result<ServerDetailResponse>> CreateAsync(Guid workspaceId, CreateServerRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var name = request.Name.Trim();
        if (await servers.NameExistsAsync(workspaceId, name, null, ct)) return ServerErrors.NameTaken(name);
        var useWorkspaceKey = request.Auth is WorkspaceKeyServerAuth;
        Credential? saved = null;
        if (request.Auth is SavedCredentialServerAuth pick)
        {
            var found = await SavedCredentialAsync(workspaceId, pick.CredentialId, ct);
            if (found.IsFailed) return found.ToResult();
            saved = found.Value;
        }
        // The workspace key and library credentials are shared by design: a credential name only applies to one entered here.
        var credentialName = useWorkspaceKey || saved is not null || string.IsNullOrWhiteSpace(request.CredentialName)
            ? null
            : request.CredentialName.Trim();
        if (credentialName is not null && await credentials.NameExistsAsync(workspaceId, credentialName, ct))
            return ServerErrors.CredentialNameTaken(credentialName);

        var workspaceKey = useWorkspaceKey ? await workspaceKeys.GetOrAddCredentialAsync(workspaceId, ct) : null;
        var auth = workspaceKey is not null ? ssh.Decrypt(workspaceKey)
            : saved is not null ? ssh.Decrypt(saved)
            : ServerSsh.ToSshAuth(request.Auth);
        var target = new SshTarget(request.Host.Trim(), request.Port, request.Username.Trim(), auth);
        var probed = await ProbeAsync(target, request.TrustedHostKeyFingerprint, ct);
        if (probed.IsFailed) return probed.ToResult();

        var now = Now;
        Credential credential;
        if (workspaceKey is not null || saved is not null)
        {
            credential = workspaceKey ?? saved!;
        }
        else
        {
            var encrypted = EncryptOrError(workspaceId, request.Auth);
            if (encrypted.IsFailed) return encrypted.ToResult();
            var (type, ciphertext, keyAlgorithm, keyFingerprint) = encrypted.Value;
            credential = new Credential(workspaceId, credentialName, type, ciphertext, keyAlgorithm, keyFingerprint, now);
            await credentials.AddAsync(credential, ct);
        }
        credential.MarkUsed(now);
        var probe = probed.Value;
        var server = new Server(workspaceId, name, target.Host, target.Port, target.Username, credential.Id,
            probe.HostKey.Algorithm, probe.HostKey.Fingerprint, now);
        await servers.AddAsync(server, ct);
        Record(server, probe, now);
        await servers.AddSampleAsync(new ServerMetricSample(workspaceId, server.Id, ServerSsh.ToDomain(probe.Metrics!), now), ct);
        await servers.SaveChangesAsync(ct);

        await audit.RecordAsync(ServerAudit.Created(server), ct);
        // "Save as reusable credential": a library credential is born here, so it is traced like one made on its page.
        if (credentialName is not null)
            await audit.RecordAsync(CredentialAudit.Created(credential, CredentialAudit.Sources.ServerForm,
                new Dictionary<string, object?> { [CredentialAudit.Details.ServerId] = server.Id }), ct);
        return await DetailAsync(server, ct);
    }

    public async Task<Result<ServerDetailResponse>> UpdateAsync(Guid workspaceId, Guid serverId, UpdateServerRequest request, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);
        var name = request.Name.Trim();
        if (await servers.NameExistsAsync(workspaceId, name, serverId, ct)) return ServerErrors.NameTaken(name);
        var credential = (await credentials.FindAsync(workspaceId, server.CredentialId, ct))!;

        var host = request.Host.Trim();
        var username = request.Username.Trim();
        // A stored secret only goes to the machine it was saved for (never to a host typed in a request).
        if (request.Auth is null && (host != server.Host || request.Port != server.Port)) return ServerErrors.CredentialNeeded;
        var connectionChanged = host != server.Host || request.Port != server.Port || username != server.Username
                                || request.Auth is not null || request.TrustedHostKeyFingerprint != server.HostKeyFingerprint;
        var now = Now;
        var previousCredentialId = server.CredentialId;
        Credential? replaced = null;
        if (connectionChanged)
        {
            var workspaceKey = request.Auth is WorkspaceKeyServerAuth ? await workspaceKeys.GetOrAddCredentialAsync(workspaceId, ct) : null;
            Credential? saved = null;
            if (request.Auth is SavedCredentialServerAuth pick)
            {
                var found = await SavedCredentialAsync(workspaceId, pick.CredentialId, ct);
                if (found.IsFailed) return found.ToResult();
                saved = found.Value;
            }
            var shared = workspaceKey ?? saved;
            var auth = shared is not null ? ssh.Decrypt(shared)
                : request.Auth is null ? ssh.Decrypt(credential)
                : ServerSsh.ToSshAuth(request.Auth);
            var probed = await ProbeAsync(new SshTarget(host, request.Port, username, auth), request.TrustedHostKeyFingerprint, ct);
            if (probed.IsFailed) return probed.ToResult();

            if (shared is not null)
            {
                if (shared.Id != credential.Id) replaced = credential;
                credential = shared;
            }
            else if (request.Auth is not null)
            {
                var encrypted = EncryptOrError(workspaceId, request.Auth);
                if (encrypted.IsFailed) return encrypted.ToResult();
                var (type, ciphertext, keyAlgorithm, keyFingerprint) = encrypted.Value;
                if (credential.IsPrivate && !credential.IsWorkspaceKey)
                {
                    credential.Replace(type, ciphertext, keyAlgorithm, keyFingerprint, now);
                }
                else
                {
                    // A shared credential is never changed from one server's dialog: this server gets its own.
                    if (!credential.IsWorkspaceKey) replaced = credential;
                    credential = new Credential(workspaceId, null, type, ciphertext, keyAlgorithm, keyFingerprint, now);
                    await credentials.AddAsync(credential, ct);
                }
            }

            var probe = probed.Value;
            credential.MarkUsed(now);
            server.UpdateConnection(host, request.Port, username, credential.Id, now);
            server.TrustHostKey(probe.HostKey.Algorithm, probe.HostKey.Fingerprint, now);
            Record(server, probe, now);
            await servers.AddSampleAsync(new ServerMetricSample(workspaceId, server.Id, ServerSsh.ToDomain(probe.Metrics!), now), ct);
        }

        server.Rename(name, now);
        // A private credential this server stopped using is removed when nothing else uses it (like on delete); library
        // credentials and the TimeOps key stay.
        Guid? deletedCredentialId = null;
        if (replaced is { IsPrivate: true, IsWorkspaceKey: false } && !await servers.IsCredentialInUseAsync(workspaceId, replaced.Id, [serverId], ct))
        {
            credentials.Delete(replaced);
            deletedCredentialId = replaced.Id;
        }
        await servers.SaveChangesAsync(ct);
        await audit.RecordAsync(ServerAudit.Updated(server, connectionChanged, server.CredentialId != previousCredentialId, deletedCredentialId), ct);
        return await DetailAsync(server, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid serverId, CancellationToken ct)
    {
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);
        if (await clusters.IsServerInClusterAsync(workspaceId, serverId, ct)) return ServerErrors.InCluster(server.Name);
        if (await dockerHosts.IsServerUsedAsync(workspaceId, serverId, ct)) return ServerErrors.HasDockerHost(server.Name);
        await DeleteServersAsync(workspaceId, [server], ct);
        return Result.Ok();
    }

    public async Task<Result> DeleteManyAsync(Guid workspaceId, DeleteServersRequest request, CancellationToken ct)
    {
        var validation = await deleteManyValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var found = new List<Server>();
        foreach (var serverId in request.Ids.Distinct())
        {
            var server = await servers.FindAsync(workspaceId, serverId, ct);
            if (server is null) return ServerErrors.NotFound(serverId);
            if (await clusters.IsServerInClusterAsync(workspaceId, serverId, ct)) return ServerErrors.InCluster(server.Name);
            if (await dockerHosts.IsServerUsedAsync(workspaceId, serverId, ct)) return ServerErrors.HasDockerHost(server.Name);
            found.Add(server);
        }
        await DeleteServersAsync(workspaceId, found, ct);
        return Result.Ok();
    }

    /// <summary>One save: the servers, and each credential no remaining server uses.</summary>
    private async Task DeleteServersAsync(Guid workspaceId, IReadOnlyList<Server> deleted, CancellationToken ct)
    {
        var deletedIds = deleted.Select(s => s.Id).ToHashSet();
        foreach (var server in deleted) servers.Delete(server);
        // A private credential nobody uses any more is deleted too; library credentials are managed on their own page.
        // The workspace key (TimeOps key) stays: it is installed on machines and shown for new servers.
        var deletedCredentials = new HashSet<Guid>();
        foreach (var credentialId in deleted.Select(s => s.CredentialId).Distinct())
        {
            var credential = await credentials.FindAsync(workspaceId, credentialId, ct);
            if (credential is { IsPrivate: true, IsWorkspaceKey: false }
                && !await servers.IsCredentialInUseAsync(workspaceId, credentialId, deletedIds, ct))
            {
                credentials.Delete(credential);
                deletedCredentials.Add(credentialId);
            }
        }
        await servers.SaveChangesAsync(ct);
        foreach (var server in deleted)
            await audit.RecordAsync(ServerAudit.Deleted(server, deletedCredentials.Contains(server.CredentialId) ? server.CredentialId : null), ct);
    }

    /// <summary>Connects with the trusted key and reads facts + one metrics sample; SSH failures become errors.</summary>
    private async Task<Result<ProbeResult>> ProbeAsync(SshTarget target, string trustedFingerprint, CancellationToken ct)
    {
        try
        {
            var probe = await ssh.ProbeAsync(target, trustedFingerprint, facts: true, metrics: true, ct);
            if (!probe.Facts!.IsLinux) return ServerErrors.UnsupportedOs(probe.Facts.Os);
            return probe;
        }
        catch (SshConnectException error)
        {
            return error.Failure switch
            {
                SshFailure.HostKeyMismatch => ServerErrors.HostKeyMismatch(error.PresentedHostKey!.Fingerprint),
                SshFailure.InvalidKey => ServerErrors.InvalidKey(error.Message),
                _ => ServerErrors.ConnectionFailed(error.Message),
            };
        }
        catch (FormatException error)
        {
            return ServerErrors.ConnectionFailed(ServerStatusReasons.MetricsUnreadable(error.Message));
        }
    }

    private Result<(CredentialType, string, string?, string?)> EncryptOrError(Guid workspaceId, ServerAuth auth)
    {
        try
        {
            return ssh.Encrypt(workspaceId, auth);
        }
        catch (SshConnectException error)
        {
            return ServerErrors.InvalidKey(error.Message);
        }
    }

    private static void Record(Server server, ProbeResult probe, DateTime now)
    {
        var facts = ServerSsh.ToDomain(probe.Facts!);
        server.RecordFacts(facts, now);
        server.RecordSample(ServerSsh.ToDomain(probe.Metrics!), now, ServerSsh.Warning(facts));
    }

    private async Task<Result<ServerDetailResponse>> DetailAsync(Server server, CancellationToken ct)
    {
        var credential = (await credentials.FindAsync(server.WorkspaceId, server.CredentialId, ct))!;
        var history = await servers.ListSamplesAsync(server.WorkspaceId, server.Id, Now - options.Value.Retention, ct);
        return server.ToDetail(credential, history);
    }

    /// <summary>A library credential a server may log in with (ssh_key or username_password).</summary>
    private async Task<Result<Credential>> SavedCredentialAsync(Guid workspaceId, Guid credentialId, CancellationToken ct)
    {
        var credential = await credentials.FindAsync(workspaceId, credentialId, ct);
        if (credential is null || (credential.IsPrivate && !credential.IsWorkspaceKey)) return CredentialErrors.NotFound(credentialId);
        return CredentialConsumers.Allows(CredentialConsumers.ServerKinds, credential)
            ? credential
            : CredentialConsumers.NotSupported(credential, CredentialConsumers.Server, CredentialConsumers.ServerKinds);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

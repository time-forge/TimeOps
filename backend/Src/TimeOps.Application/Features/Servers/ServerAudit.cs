using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Servers;

/// <summary>Audit entries of servers. Details name the connection (host, port, credential id), never a secret.</summary>
public static class ServerAudit
{
    public const string TargetType = "Server";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Host = "host";
        public const string Port = "port";
        public const string CredentialId = "credentialId";
        public const string CredentialChanged = "credentialChanged";
        public const string ConnectionChanged = "connectionChanged";
        public const string CredentialDeleted = "credentialDeleted";
    }

    public static AuditEntry Created(Server server) =>
        Entry(server, AuditActions.ServerCreate, Connection(server));

    public static AuditEntry Updated(Server server, bool connectionChanged, bool credentialChanged, Guid? deletedCredentialId) =>
        Entry(server, AuditActions.ServerUpdate, new Dictionary<string, object?>(Connection(server))
        {
            [Details.ConnectionChanged] = connectionChanged,
            [Details.CredentialChanged] = credentialChanged,
            [Details.CredentialDeleted] = deletedCredentialId,
        });

    /// <param name="deletedCredentialId">Its private credential, deleted with it (no other server used it).</param>
    public static AuditEntry Deleted(Server server, Guid? deletedCredentialId) =>
        Entry(server, AuditActions.ServerDelete,
            new Dictionary<string, object?>(Connection(server)) { [Details.CredentialDeleted] = deletedCredentialId });

    private static Dictionary<string, object?> Connection(Server server) => new()
    {
        [Details.Host] = server.Host,
        [Details.Port] = server.Port,
        [Details.CredentialId] = server.CredentialId,
    };

    private static AuditEntry Entry(Server server, string action, IReadOnlyDictionary<string, object?> details) =>
        new(server.WorkspaceId, AuditCategory.Server, action, AuditOutcome.Succeeded, TargetType, server.Id.ToString(), server.Name,
            null, details);
}

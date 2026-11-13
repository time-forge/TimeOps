using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Credentials;

/// <summary>
/// Audit entries of credentials, shared by every service that creates, changes or uses one (credentials page, server
/// form, repository tests, the startup move). Details name things (kind, fields, host); never a secret value.
/// </summary>
public static class CredentialAudit
{
    public const string TargetType = "Credential";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Kind = "kind";
        public const string Changed = "changed";
        public const string Source = "source";
        public const string Purpose = "purpose";
        public const string Destination = "destination";
        public const string RepositoryId = "repositoryId";
        public const string ServerId = "serverId";
    }

    /// <summary>Where a credential was created from (<see cref="Details.Source"/>).</summary>
    public static class Sources
    {
        public const string Library = "library";
        public const string ServerForm = "server_form";
        public const string Migration = "migration";
    }

    /// <summary>Which fields an update changed (<see cref="Details.Changed"/>).</summary>
    public static class Fields
    {
        public const string Description = "description";
        public const string Username = "username";
        public const string Secret = "secret";
    }

    /// <summary>Why a secret was used (<see cref="Details.Purpose"/>).</summary>
    public static class Purposes
    {
        public const string RepositoryTest = "repository_test";
        public const string ServerTest = "server_test";
    }

    public static AuditEntry Created(Credential credential, string source, IReadOnlyDictionary<string, object?>? extra = null) =>
        Entry(credential, AuditActions.CredentialCreate, new Dictionary<string, object?>(extra ?? new Dictionary<string, object?>())
        {
            [Details.Kind] = credential.Type.Label(),
            [Details.Source] = source,
        });

    public static AuditEntry Updated(Credential credential, IReadOnlyList<string> changed) =>
        Entry(credential, AuditActions.CredentialUpdate,
            new Dictionary<string, object?> { [Details.Kind] = credential.Type.Label(), [Details.Changed] = changed });

    public static AuditEntry Deleted(Credential credential) =>
        Entry(credential, AuditActions.CredentialDelete, new Dictionary<string, object?> { [Details.Kind] = credential.Type.Label() });

    /// <summary>
    /// A library credential's secret about to be sent somewhere on a user's request (a test): who sent which credential
    /// to which host or URL. Recorded <b>before</b> the secret leaves, so a failed or timed-out attempt is traced too.
    /// </summary>
    public static AuditEntry Used(Credential credential, string purpose, string destination,
        IReadOnlyDictionary<string, object?>? extra = null) =>
        Entry(credential, AuditActions.CredentialUse, new Dictionary<string, object?>(extra ?? new Dictionary<string, object?>())
        {
            [Details.Kind] = credential.Type.Label(),
            [Details.Purpose] = purpose,
            [Details.Destination] = destination,
        });

    private static AuditEntry Entry(Credential credential, string action, IReadOnlyDictionary<string, object?> details) =>
        new(credential.WorkspaceId, AuditCategory.Credential, action, AuditOutcome.Succeeded, TargetType, credential.Id.ToString(),
            credential.Name ?? CredentialMappings.WorkspaceKeyName, null, details);
}

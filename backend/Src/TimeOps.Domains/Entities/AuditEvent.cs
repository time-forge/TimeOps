using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>Area an audit event belongs to (filterable; stored lowercase).</summary>
public enum AuditCategory
{
    ClusterResource,
    WorkspaceSecret,
    Cluster,
    Server,
    Application,
    Auth,
    SourceRepository,
    Credential,
    Environment,
    Docker,
    Settings,
    /// <summary>Workspaces created, renamed, deleted (the delete at installation level).</summary>
    Workspace,
    Pipeline,
}

public enum AuditOutcome
{
    Succeeded,
    Failed,
    Denied,
}

/// <summary>Action names of audit events (stable: stored and filtered on).</summary>
public static class AuditActions
{
    public const string SecretReveal = "secret.reveal";
    public const string SecretUpdate = "secret.update";
    public const string ResourceUpdate = "resource.update";
    public const string ResourceDelete = "resource.delete";
    public const string WorkloadRestart = "workload.restart";
    public const string WorkloadScale = "workload.scale";
    public const string PodExec = "pod.exec";
    public const string DockerExec = "docker.exec";
    public const string DockerDomainCreate = "docker.domain.create";
    public const string DockerDomainUpdate = "docker.domain.update";
    public const string DockerDomainDelete = "docker.domain.delete";
    public const string DockerProxyInstall = "docker.proxy.install";
    public const string DockerProxyCaChange = "docker.proxy.ca_change";
    public const string DockerVolumeDelete = "docker.volume.delete";
    public const string DockerContainerStart = "docker.container.start";
    public const string DockerContainerStop = "docker.container.stop";
    public const string DockerContainerRestart = "docker.container.restart";
    public const string DockerContainerDelete = "docker.container.delete";
    public const string DockerImageDelete = "docker.image.delete";
    public const string DockerImagePrune = "docker.image.prune";
    public const string DockerImageTag = "docker.image.tag";
    public const string DockerImageUntag = "docker.image.untag";
    public const string DockerNetworkDelete = "docker.network.delete";
    public const string DockerBuildCachePrune = "docker.build_cache.prune";
    public const string BaseDomainCreate = "docker.base_domain.create";
    public const string BaseDomainUpdate = "docker.base_domain.update";
    public const string BaseDomainDelete = "docker.base_domain.delete";
    public const string VariableCreate = "variable.create";
    public const string VariableUpdate = "variable.update";
    public const string VariableDelete = "variable.delete";
    public const string VariableGroupCreate = "variable_group.create";
    public const string VariableGroupUpdate = "variable_group.update";
    public const string VariableGroupDelete = "variable_group.delete";
    public const string SourceRepositoryCreate = "source_repository.create";
    public const string SourceRepositoryUpdate = "source_repository.update";
    public const string SourceRepositoryDelete = "source_repository.delete";
    public const string CredentialCreate = "credential.create";
    public const string CredentialUpdate = "credential.update";
    public const string CredentialDelete = "credential.delete";
    /// <summary>A library credential's secret sent to a host or URL on a user's request (a test); details name where.</summary>
    public const string CredentialUse = "credential.use";
    public const string ServerCreate = "server.create";
    public const string ServerUpdate = "server.update";
    public const string ServerDelete = "server.delete";
    public const string ServerFileUpload = "server.file.upload";
    public const string ServerFileDownload = "server.file.download";
    public const string ServerFileRename = "server.file.rename";
    public const string ServerFileDelete = "server.file.delete";
    public const string ServerDirectoryCreate = "server.directory.create";
    public const string EnvironmentCreate = "environment.create";
    public const string EnvironmentUpdate = "environment.update";
    public const string EnvironmentDelete = "environment.delete";
    public const string EnvironmentReorder = "environment.reorder";
    public const string PipelineCreate = "pipeline.create";
    public const string PipelineUpdate = "pipeline.update";
    public const string PipelineDelete = "pipeline.delete";
    /// <summary>A user's password set from the host's command line (<c>reset-password</c>); no actor (System).</summary>
    public const string UserPasswordReset = "user.password_reset";
    /// <summary>A user changed their own password, signed in.</summary>
    public const string UserPasswordChange = "user.password_change";
    public const string UserTwoFactorEnable = "user.two_factor_enable";
    public const string UserTwoFactorDisable = "user.two_factor_disable";
    /// <summary>Two-factor of a user turned off by a system admin (phone and recovery codes lost).</summary>
    public const string UserTwoFactorReset = "user.two_factor_reset";
    public const string UserRecoveryCodesCreate = "user.recovery_codes_create";
    /// <summary>Someone signed in, or changed two-factor, with a recovery code instead of the app.</summary>
    public const string UserRecoveryCodeUse = "user.recovery_code_use";
    /// <summary>A user created by a system admin; details name its roles.</summary>
    public const string UserCreate = "user.create";
    /// <summary>A user's roles replaced by a system admin; details name the new roles.</summary>
    public const string UserRolesUpdate = "user.roles_update";
    /// <summary>A user locked out by a system admin, until unlocked.</summary>
    public const string UserLock = "user.lock";
    public const string UserUnlock = "user.unlock";
    /// <summary>A user deleted by a system admin, with its roles and access tokens.</summary>
    public const string UserDelete = "user.delete";
    /// <summary>What a role may do, changed by a system admin; details name the permissions granted and removed.</summary>
    public const string RolePermissionsUpdate = "role.permissions_update";
    public const string RoleCreate = "role.create";
    public const string RoleDelete = "role.delete";
    public const string ApiTokenCreate = "token.create";
    public const string ApiTokenRevoke = "token.revoke";
    /// <summary>Every token of a user revoked at once (password reset).</summary>
    public const string ApiTokenRevokeAll = "token.revoke_all";
    /// <summary>A settings section saved (installation or workspace); details name the section and the changed fields.</summary>
    public const string SettingsUpdate = "settings.update";
    /// <summary>A rule for requests to TimeOps; details name the changed fields, never their values.</summary>
    public const string SecurityRuleCreate = "security_rule.create";
    public const string SecurityRuleUpdate = "security_rule.update";
    public const string SecurityRuleDelete = "security_rule.delete";
    /// <summary>In the new workspace's trail; details name its slug.</summary>
    public const string WorkspaceCreate = "workspace.create";
    /// <summary>Details name the changed fields and the previous name and slug; never the description's text.</summary>
    public const string WorkspaceUpdate = "workspace.update";
    /// <summary>Installation level (no workspace): the workspace's own trail can no longer be opened.</summary>
    public const string WorkspaceDelete = "workspace.delete";
}

/// <summary>
/// One audited action (who did what to which object, when, with which outcome). Append-only: never updated or
/// deleted except by retention. No foreign keys, so the history outlives deleted workspaces, clusters and users.
/// <see cref="Details"/> is a small JSON object that names things (keys, replicas), <b>never secret values</b>.
/// Not an <c>AggregateRoot</c>: it has its own time and actor and no "updated" state.
/// </summary>
public sealed class AuditEvent : Entity<Guid>
{
    public const int ActionMaxLength = 100;
    public const int ActorNameMaxLength = 256;
    public const int TargetTypeMaxLength = 50;
    public const int TargetKeyMaxLength = 600;
    public const int TargetNameMaxLength = 600;
    public const int DetailsMaxLength = 4000;
    public const int TraceIdMaxLength = 32;
    /// <summary>Stored when the actor is unknown (no user: workers, startup).</summary>
    public const string SystemActor = "System";

    public AuditEvent(Guid? workspaceId, DateTime occurredAt, AuditCategory category, string action, AuditOutcome outcome,
        Guid? actorUserId, string? actorName, Guid? clusterId, string targetType, string targetKey, string targetName, string? details,
        string? traceId)
        : base(Guid.CreateVersion7())
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetKey);
        if (details is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(details.Length, DetailsMaxLength, nameof(details));
        WorkspaceId = workspaceId;
        OccurredAt = occurredAt;
        Category = category;
        Action = Bound(action, ActionMaxLength);
        Outcome = outcome;
        ActorUserId = actorUserId;
        ActorName = Bound(string.IsNullOrWhiteSpace(actorName) ? SystemActor : actorName, ActorNameMaxLength);
        ClusterId = clusterId;
        TargetType = Bound(targetType, TargetTypeMaxLength);
        TargetKey = Bound(targetKey, TargetKeyMaxLength);
        TargetName = Bound(targetName, TargetNameMaxLength);
        Details = details;
        TraceId = traceId is null ? null : Bound(traceId, TraceIdMaxLength);
    }

    private AuditEvent()
    {
    }

    /// <summary>Null for installation-level events (login, users).</summary>
    public Guid? WorkspaceId { get; private set; }

    public DateTime OccurredAt { get; private set; }

    public AuditCategory Category { get; private set; }

    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public string Action { get; private set; } = null!;

    public AuditOutcome Outcome { get; private set; }

    public Guid? ActorUserId { get; private set; }

    /// <summary>The actor's name when it happened (a later rename does not change the history).</summary>
    public string ActorName { get; private set; } = null!;

    public Guid? ClusterId { get; private set; }

    /// <summary>Kind of object, e.g. <c>Secret</c>, <c>Deployment</c>, <c>Server</c>.</summary>
    public string TargetType { get; private set; } = null!;

    /// <summary>
    /// Stable key of the object for its history: Kubernetes objects <c>Kind/namespace/name</c> (a recreated object keeps
    /// its history; the uid goes in <see cref="Details"/>), TimeOps entities their id.
    /// </summary>
    public string TargetKey { get; private set; } = null!;

    /// <summary>Display name, e.g. <c>default/db</c>.</summary>
    public string TargetName { get; private set; } = null!;

    public string? Details { get; private set; }

    /// <summary>W3C trace id of the request (matches the logs).</summary>
    public string? TraceId { get; private set; }

    private static string Bound(string text, int max) => text.Length > max ? text[..max] : text;
}

using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Variables;

namespace TimeOps.Contracts.Docker;

public enum DockerHostKind
{
    /// <summary>One server running the Docker daemon (<c>docker compose</c>).</summary>
    Standalone,
}

/// <param name="ServerId">A server of the workspace; at most one Docker host per server.</param>
/// <param name="Name">Null or empty = the server's name.</param>
public sealed record CreateDockerHostRequest(Guid ServerId, string? Name);

/// <param name="ServerName">Null when the server was deleted meanwhile.</param>
/// <param name="UsesSudo">The login user reaches the daemon only through <c>sudo -n</c>.</param>
/// <param name="CheckError">Why the last check failed; null when it succeeded or none ran.</param>
public sealed record DockerHostResponse(
    Guid Id,
    string Name,
    DockerHostKind Kind,
    Guid ServerId,
    string? ServerName,
    string? ServerHost,
    string? DockerVersion,
    string? ComposeVersion,
    bool UsesSudo,
    DateTime? CheckedAt,
    string? CheckError,
    int ApplicationCount,
    DateTime CreatedAt);

/// <summary>
/// Resource limits of a template application's containers; a null field = no limit.
/// </summary>
/// <param name="MemoryLimitMib">Memory limit in MiB (6 to 1,048,576).</param>
/// <param name="CpuLimitMillicores">CPU limit in thousandths of a core (10 to 256,000, a multiple of 10): 500 = 0.5 core.</param>
/// <param name="MemoryReservationMib">Soft memory limit in MiB, applied only when the host runs short of memory (not a
/// guaranteed amount); not above <paramref name="MemoryLimitMib"/>.</param>
/// <param name="MemorySwapMib">Swap on top of the memory limit in MiB: 0 = none, -1 = unlimited; needs <paramref name="MemoryLimitMib"/>.</param>
/// <param name="CpuShares">Relative CPU weight when the CPU is busy, 2 to 262,144 (Docker's default 1024).</param>
/// <param name="Cpuset">Cores to run on, e.g. <c>0-3,5</c>; a core the host lacks fails the apply.</param>
public sealed record DockerResourceLimits(int? MemoryLimitMib, int? CpuLimitMillicores, int? MemoryReservationMib = null,
    int? MemorySwapMib = null, int? CpuShares = null, string? Cpuset = null);

/// <param name="Name">The compose project name on the host: a lowercase DNS label (≤ 63), unique per host; never changes.</param>
/// <param name="Compose">The compose file (YAML), ≤ 64,000 UTF-8 bytes. Encrypted at rest, never logged.</param>
/// <param name="TimeoutSeconds">How long <c>compose up --wait</c> waits for the services, 30–3600; null = 300.</param>
/// <param name="VariableGroupIds">Variable groups <c>${{ secrets.NAME }}</c> resolves from, in order (the last holding a name wins);
/// null = the workspace's default group. Only groups without scopes (phase 2a).</param>
/// <param name="Compose">The compose file; null when <paramref name="Template"/> is set (one of the two).</param>
/// <param name="Template">A template name (<c>GET docker-templates</c>): the compose file is rendered from <paramref name="Inputs"/>.</param>
/// <param name="Inputs">Template inputs: name → value (empty = the default); secret inputs go in <paramref name="SecretInputs"/>.</param>
/// <param name="SecretInputs">
/// Template secret inputs: name → value. Exactly <c>${{ secrets.NAME }}</c> = that workspace secret; any other value is
/// stored encrypted on the application; empty or missing = generated.
/// </param>
/// <param name="Limits">Template applications only; null = no limits.</param>
/// <param name="EnvironmentId">The environment it belongs to (null = none); placement rules of the Docker host apply.</param>
public sealed record CreateDockerAppRequest(Guid DockerHostId, string Name, string? Compose, int? TimeoutSeconds,
    IReadOnlyList<Guid>? VariableGroupIds = null, string? Template = null, IReadOnlyDictionary<string, string?>? Inputs = null,
    IReadOnlyDictionary<string, string?>? SecretInputs = null, DockerResourceLimits? Limits = null, Guid? EnvironmentId = null);

/// <param name="Compose">Compose applications only.</param>
/// <param name="VariableGroupIds">null = keep the attached groups.</param>
/// <param name="Inputs">Template applications only (all inputs; empty = the default).</param>
/// <param name="SecretInputs">
/// Template applications only: <c>${{ secrets.NAME }}</c> = reference that workspace secret, another value = replace the
/// stored value, empty or missing = keep.
/// </param>
/// <param name="Limits">Template applications only; null = keep the current ones, a field null = no limit.</param>
/// <param name="EnvironmentId">The environment it belongs to; <b>null = none</b> (like Kubernetes applications).</param>
public sealed record UpdateDockerAppRequest(string? Compose, int? TimeoutSeconds, IReadOnlyList<Guid>? VariableGroupIds = null,
    IReadOnlyDictionary<string, string?>? Inputs = null, IReadOnlyDictionary<string, string?>? SecretInputs = null,
    DockerResourceLimits? Limits = null, Guid? EnvironmentId = null);

public enum DockerTemplateInputType
{
    Text,
    Number,
    Select,
    /// <summary>A value stored encrypted on the application, or <c>${{ secrets.NAME }}</c>; empty = generated (create) or kept (edit).</summary>
    Secret,
}

public sealed record DockerTemplateInputResponse(string Name, string Label, DockerTemplateInputType Type, string? Description, string? Default,
    bool Required, string? Pattern, int? Min, int? Max, IReadOnlyList<string> Options, int? Generate);

/// <summary>A built-in template: the form (<paramref name="Inputs"/>, in order) of a Docker application.</summary>
/// <param name="Category">Picker group (e.g. <c>database</c>); null = none.</param>
/// <param name="Icon">Icon slug for the picker (e.g. <c>postgresql</c>); null = a generic icon.</param>
public sealed record DockerTemplateResponse(string Name, string Title, string Description, int Version, string? Category, string? Icon,
    IReadOnlyList<DockerTemplateInputResponse> Inputs);

/// <summary>A container port (compose <c>Publishers</c>).</summary>
/// <param name="HostIp">The host address it is published on (<c>0.0.0.0</c>, <c>::</c>, <c>127.0.0.1</c>); empty when not published.</param>
/// <param name="HostPort">Null when the port is only exposed to the project network.</param>
/// <param name="Protocol"><c>tcp</c> or <c>udp</c>.</param>
public sealed record DockerPortResponse(string HostIp, int? HostPort, int ContainerPort, string Protocol);

/// <param name="Health">Empty when the service has no health check.</param>
/// <param name="Ports">Published and exposed ports; a port published on several host addresses is listed once per address.</param>
/// <param name="Networks">Networks the container is attached to (built-in ones left out, sorted); null when recorded before
/// networks were stored (unknown).</param>
/// <param name="Id">Details from the container's inspect (spec 2026-12-20-docker-app-resource-view-design): null when recorded
/// before they were stored, when the inspect failed, or when they were shed to fit the column; never a sign of a problem.</param>
/// <param name="ExitCode">Set only for an exited or dead container.</param>
public sealed record DockerContainerResponse(string Service, string Name, string Image, string State, string Health, string Status,
    IReadOnlyList<DockerPortResponse> Ports, IReadOnlyList<string>? Networks = null,
    string? Id = null, string? ImageId = null, int? RestartCount = null, int? ExitCode = null,
    DateTime? StartedAt = null, DateTime? FinishedAt = null, IReadOnlyList<DockerContainerMountResponse>? Mounts = null);

/// <summary>
/// How to reach a template application's main service; never holds a password. Inside the project network:
/// <paramref name="InternalHost"/>:<paramref name="InternalPort"/>. From outside: <paramref name="ExternalHost"/>:<paramref name="ExternalPort"/>,
/// both null until the last container state shows the port published.
/// </summary>
/// <param name="ExternalHost">The Docker host's server address; null when the port is not published (or the server is gone).</param>
/// <param name="ExternalPort">The published host port of <paramref name="Service"/>'s <paramref name="InternalPort"/>.</param>
/// <param name="PasswordInput">The secret input whose value is stored on the application (reveal with <c>POST …/template-values/{input}/reveal</c>).</param>
/// <param name="PasswordSecret">The workspace secret holding the password, when the input references one.</param>
/// <param name="UrlTemplate">Pattern with <c>{user}</c>, <c>{password}</c>, <c>{host}</c>, <c>{port}</c>, <c>{database}</c>.</param>
/// <param name="SharedNetwork">The host's shared network (<c>timeops-network</c>) when the service's container is attached to it
/// in the last container state; null otherwise (not deployed, deployed before, or recreated outside TimeOps).</param>
/// <param name="SharedHost">The name other applications on <paramref name="SharedNetwork"/> reach it by (the application's
/// name), at <paramref name="InternalPort"/>; null when not attached.</param>
public sealed record DockerConnectionResponse(string Scheme, string Service, string InternalHost, int InternalPort, string? ExternalHost,
    int? ExternalPort, string? Database, string? User, string? PasswordInput, string? PasswordSecret, string UrlTemplate,
    string? SharedNetwork = null, string? SharedHost = null);

public sealed record DockerAppSummaryResponse(
    Guid Id,
    string Name,
    Guid DockerHostId,
    string? DockerHostName,
    bool Deployed,
    int Revision,
    DateTime? LastAppliedAt,
    Guid? LastRunId,
    int ContainerCount,
    int RunningCount,
    DateTime CreatedAt,
    string? Template,
    DockerLastRunResponse? LastRun,
    bool NeedsApply,
    AppEnvironmentResponse? Environment = null);

/// <summary>The application's latest run (any mode); <paramref name="At"/> = finished, else started, else queued.</summary>
public sealed record DockerLastRunResponse(Guid Id, DockerAppRunMode Mode, RunStatus Status, DateTime At);

/// <summary>A template secret input's stored value (reveal / copy).</summary>
public sealed record DockerTemplateValueResponse(string Input, string Value);

/// <param name="Compose">Null when it cannot be decrypted (<paramref name="ComposeUnreadable"/>).</param>
/// <param name="VariableGroupIds">Attached variable groups in resolution order.</param>
/// <param name="SecretRefs">Workspace secret names the compose file references.</param>
/// <param name="ComposeProject">The compose project on the host (containers <c>&lt;project&gt;-&lt;service&gt;-1</c>, volumes <c>&lt;project&gt;_&lt;volume&gt;</c>): the name plus a random suffix; never changes.</param>
/// <param name="Template">The template it was created from; null = a pasted compose file.</param>
/// <param name="Inputs">Template applications: input → value (non-secret inputs).</param>
/// <param name="TemplateSecrets">Template applications: the secret inputs given as a reference → workspace secret name (the others are stored on the application; never a value).</param>
/// <param name="Containers">The containers seen last (after a run, or a refresh) at <paramref name="ContainersAt"/>.</param>
/// <param name="Connection">Template applications whose template describes one; null otherwise.</param>
/// <param name="LastRun">The latest run (any mode); null before the first.</param>
/// <param name="NeedsApply">Deployed, but the saved configuration is not the one the host runs (saved after the last successful apply, or an older run was applied), or <paramref name="VariablesChanged"/>. Workspace secret values are not tracked.</param>
/// <param name="VariableRefs">Workspace variable names the compose file references.</param>
/// <param name="VariablesChanged">Deployed, and a referenced variable has another value (or group) than the last successful apply used.</param>
public sealed record DockerAppResponse(
    Guid Id,
    string Name,
    string ComposeProject,
    Guid DockerHostId,
    string? DockerHostName,
    string? Compose,
    bool ComposeUnreadable,
    int TimeoutSeconds,
    bool Deployed,
    int Revision,
    DateTime? LastAppliedAt,
    Guid? LastRunId,
    IReadOnlyList<DockerContainerResponse> Containers,
    DateTime? ContainersAt,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    IReadOnlyList<Guid> VariableGroupIds,
    IReadOnlyList<string> SecretRefs,
    string? Template,
    int? TemplateVersion,
    IReadOnlyDictionary<string, string> Inputs,
    IReadOnlyDictionary<string, string> TemplateSecrets,
    DockerConnectionResponse? Connection,
    DockerLastRunResponse? LastRun,
    bool NeedsApply,
    DockerResourceLimits Limits,
    IReadOnlyList<string> VariableRefs,
    bool VariablesChanged,
    AppEnvironmentResponse? Environment = null);

/// <summary>Docker applications list. <see cref="Search"/> matches the name.</summary>
/// <param name="EnvironmentId">Only applications of this environment.</param>
public sealed record DockerAppListRequest(int? Page, int? PageSize, Guid? DockerHostId, string? Search, string? SortBy = null, bool? SortDesc = null,
    Guid? EnvironmentId = null);

public enum DockerAppRunMode
{
    /// <summary><c>compose config</c>: checks the file and lists services and images; changes nothing.</summary>
    Plan,
    /// <summary>Writes the compose file, pulls, <c>up -d --remove-orphans --wait</c>.</summary>
    Apply,
    /// <summary><c>compose down --remove-orphans</c>; volumes and the project directory stay.</summary>
    Uninstall,
}

/// <param name="FromRunId">Run again with that run's compose file instead of the application's current one.</param>
/// <param name="ConfirmEnvironment">The environment's name (ignoring case), required for apply / uninstall in a protected environment.</param>
public sealed record StartDockerAppRunRequest(DockerAppRunMode Mode, Guid? FromRunId = null, string? ConfirmEnvironment = null);

public sealed record DockerAppRunResponse(
    Guid Id,
    Guid AppId,
    Guid DockerHostId,
    string AppName,
    DockerAppRunMode Mode,
    RunStatus Status,
    int? Revision,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    long LastSeq,
    bool LogTruncated);

public enum DockerPlannedKind
{
    Container,
    Network,
    Volume,
    /// <summary>A service's image to pull (the name is the service).</summary>
    Image,
}

public enum DockerPlannedAction
{
    /// <summary>Running already with the same configuration.</summary>
    Unchanged,
    /// <summary>Exists but stopped: started again.</summary>
    Start,
    Pull,
    Create,
    /// <summary>Removed and created again: the service is interrupted.</summary>
    Recreate,
    /// <summary>No longer in the file: stopped and removed.</summary>
    Remove,
}

/// <param name="Service">The compose service of a container named by compose; null otherwise.</param>
public sealed record DockerPlannedChangeResponse(DockerPlannedKind Kind, string Name, string? Service, DockerPlannedAction Action);

/// <summary>Steps use the provisioning step shape (status "running" | "ok" | "failed").</summary>
/// <param name="Changes">What the apply would do (plan) or did (apply), from <c>compose up --dry-run</c>; empty for uninstall.</param>
/// <param name="Compose">The compose file this run used; null when it cannot be decrypted.</param>
/// <param name="SecretVersions">Workspace secret name → version the run resolved; empty when it used none.</param>
/// <param name="VariableGroups">Workspace secret name → name of the group it came from (empty for a deleted group).</param>
/// <param name="Variables">Workspace variables the run resolved, with the values it used.</param>
public sealed record DockerAppRunDetailResponse(DockerAppRunResponse Run, IReadOnlyList<RunStepResponse> Steps,
    IReadOnlyList<DockerPlannedChangeResponse> Changes, IReadOnlyList<DockerContainerResponse> Containers, string? Compose,
    IReadOnlyDictionary<string, int> SecretVersions, IReadOnlyDictionary<string, string> VariableGroups,
    IReadOnlyList<AppliedVariableResponse> Variables);

/// <summary>
/// Docker application runs list (newest first). <see cref="Status"/> / <see cref="Mode"/> as the API writes them;
/// <see cref="DockerHostId"/>: runs on that Docker host (e.g. the run that keeps it busy).
/// </summary>
public sealed record DockerAppRunListRequest(int? Page, int? PageSize, Guid? AppId, string? Status, string? Mode, string? SortBy = null,
    bool? SortDesc = null, Guid? DockerHostId = null)
{
    public RunStatus? ParsedStatus => Paging.ParseName<RunStatus>(Status);

    public DockerAppRunMode? ParsedMode => Paging.ParseName<DockerAppRunMode>(Mode);
}

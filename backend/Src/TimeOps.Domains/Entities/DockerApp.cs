using System.Text.RegularExpressions;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A Docker Compose application on a <see cref="DockerHost"/> (C# <c>DockerApp</c>, table <c>docker_applications</c>).
/// The name never changes; on the host the application is the compose project <see cref="ComposeProject"/> (the name plus a
/// random suffix, spec 2026-12-09-docker-compose-project-names-design). The compose file is stored only as
/// <c>ISecretProtector</c> ciphertext (purpose <c>docker-compose</c>); each run copies it.
/// </summary>
public sealed partial class DockerApp : AggregateRoot
{
    /// <summary>A DNS label.</summary>
    public const int NameMaxLength = 63;
    /// <summary>A DNS label: the compose project on the host.</summary>
    public const int ComposeProjectMaxLength = 63;
    /// <summary>Random characters after the name in a new application's compose project.</summary>
    public const int ComposeProjectSuffixLength = 6;
    private const string ComposeProjectSuffixAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    /// <summary>Compose file limit in UTF-8 bytes.</summary>
    public const int ComposeMaxBytes = 64000;
    /// <summary>Ciphertext of the largest compose file (base64 of the bytes plus the Data Protection header).</summary>
    public const int ComposeCiphertextMaxLength = 90000;
    public const int DefaultTimeoutSeconds = 300;
    public const int MinTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 3600;
    /// <summary>JSON list of the containers seen last (service, name, image, state, health, status).</summary>
    public const int ContainersJsonMaxLength = 32000;
    public const string EmptyList = "[]";
    public const string EmptyObject = "{}";
    /// <summary>A template name (DNS label).</summary>
    public const int TemplateMaxLength = 63;
    /// <summary>JSON object input name → value of a template application (non-secret inputs).</summary>
    public const int InputsJsonMaxLength = 8000;
    /// <summary>JSON object input name → workspace secret name of the secret inputs that reference one.</summary>
    public const int TemplateSecretsJsonMaxLength = 4000;
    /// <summary>
    /// Ciphertext of the JSON object input name → value of the secret inputs stored on the application: about seven inputs
    /// of the largest size (<c>DockerTemplateParser.SecretMaxBytes</c>); raise it with a template that needs more.
    /// </summary>
    public const int TemplateValuesCiphertextMaxLength = 40000;

    /// <summary>Domains per application (each one a router of the host's proxy).</summary>
    public const int MaxDomains = 20;
    public const int RoleMaxLength = 20;

    /// <summary>Resource limits (template applications): the lowest memory limit Docker accepts, and a sane top.</summary>
    public const int MinMemoryLimitMib = 6;
    public const int MaxMemoryLimitMib = 1_048_576;
    public const int MinCpuLimitMillicores = 10;
    public const int MaxCpuLimitMillicores = 256_000;

    /// <summary>CPU limits have at most two decimals in cores.</summary>
    public const int CpuLimitStepMillicores = 10;

    /// <summary>Swap on top of the memory limit: <see cref="UnlimitedSwap"/>, or 0 (none) to <see cref="MaxMemoryLimitMib"/>.</summary>
    public const int UnlimitedSwap = -1;
    public const int MinCpuShares = 2;
    public const int MaxCpuShares = 262_144;
    public const int CpusetMaxLength = 100;

    private readonly List<DockerAppVariableGroup> _variableGroups = [];
    private readonly List<DockerAppDomain> _domains = [];

    /// <param name="composeProject">The compose project on the host; null = the name (system applications, whose project is fixed).
    /// User applications pass <see cref="NewComposeProject"/>.</param>
    public DockerApp(Guid workspaceId, Guid dockerHostId, string name, string composeCiphertext, int timeoutSeconds, string createdBy, DateTime now,
        DockerAppRole role = DockerAppRole.App, string? composeProject = null)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (dockerHostId == Guid.Empty) throw new ArgumentException("Docker host id is required.", nameof(dockerHostId));
        if (!IsValidName(name)) throw new ArgumentException("The name must be a lowercase DNS label.", nameof(name));
        WorkspaceId = workspaceId;
        DockerHostId = dockerHostId;
        Name = name;
        composeProject ??= name;
        if (!IsValidName(composeProject)) throw new ArgumentException("The compose project must be a lowercase DNS label.", nameof(composeProject));
        ComposeProject = composeProject;
        Role = role;
        ContainersJson = EmptyList;
        SecretRefsJson = EmptyList;
        VariableRefsJson = EmptyList;
        Apply(composeCiphertext, timeoutSeconds);
        _variableGroups.Add(new DockerAppVariableGroup(workspaceId, Id, workspaceId, 0)); // the default group's id is the workspace id
    }

    private DockerApp()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid DockerHostId { get; private set; }

    /// <summary>
    /// The stage it belongs to (<see cref="AppEnvironment"/>), null = none. A label, not part of a run's snapshot: deleting
    /// the environment sets it back to null. System applications have none.
    /// </summary>
    public Guid? EnvironmentId { get; private set; }

    public string Name { get; private set; } = null!;

    /// <summary>
    /// The compose project on the host (containers, networks, volumes, <c>~/.timeops/docker/&lt;project&gt;</c>); never changes.
    /// A new user application's is <see cref="NewComposeProject"/>, so it never starts on the volumes of a deleted application
    /// of the same name; system applications and rows older than 2026-12-09 have their name.
    /// </summary>
    public string ComposeProject { get; private set; } = null!;

    /// <summary>
    /// <see cref="DockerAppRole.Proxy"/>: the host's proxy (system app, at most one per host, no domains of its own);
    /// <see cref="DockerAppRole.Instance"/>: TimeOps itself (system app, one domain, never run).
    /// </summary>
    public DockerAppRole Role { get; private set; }

    /// <summary>The hostnames the host's proxy routes to this application (always loaded with it).</summary>
    public IReadOnlyList<DockerAppDomain> Domains => _domains;

    public string ComposeCiphertext { get; private set; } = null!;

    /// <summary>How long <c>compose up --wait</c> waits for the services.</summary>
    public int TimeoutSeconds { get; private set; }

    /// <summary>Increments on each successful apply.</summary>
    public int Revision { get; private set; }

    /// <summary>True after a successful apply, false after a successful uninstall.</summary>
    public bool Deployed { get; private set; }

    public DateTime? LastAppliedAt { get; private set; }

    public Guid? LastRunId { get; private set; }

    /// <summary>Increments on every save of the configuration (compose, inputs, timeout, variable groups; even an unchanged one); a run copies it.</summary>
    public int ConfigVersion { get; private set; } = 1;

    /// <summary>The <see cref="ConfigVersion"/> the last successful apply ran with; null before one.</summary>
    public int? AppliedConfigVersion { get; private set; }

    /// <summary>Deployed, but the host runs another configuration than the saved one (saved after the last apply, or an older run applied).</summary>
    public bool NeedsApply => Deployed && AppliedConfigVersion != ConfigVersion;

    public string ContainersJson { get; private set; } = EmptyList;

    /// <summary>
    /// Containers were seen on the host at the last read (a run, a refresh): also after a failed first apply, which leaves
    /// its containers but never marks the application deployed. Uninstall is allowed then, and delete treats it as deployed.
    /// </summary>
    public bool HasContainers => ContainersJson != EmptyList;

    /// <summary>Something of it may run on the host: <see cref="Deployed"/> or <see cref="HasContainers"/>.</summary>
    public bool OnHost => Deployed || HasContainers;

    public DateTime? ContainersAt { get; private set; }

    /// <summary>The template the application was created from; null = a compose file pasted by the user.</summary>
    public string? Template { get; private set; }

    /// <summary>The template's version at the last save (the compose file was rendered with it).</summary>
    public int? TemplateVersion { get; private set; }

    /// <summary>Template applications: JSON object input name → value (non-secret inputs).</summary>
    public string InputsJson { get; private set; } = EmptyObject;

    /// <summary>
    /// Template applications: JSON object input name → workspace secret name, for the secret inputs given as
    /// <c>${{ secrets.NAME }}</c>. The other secret inputs are in <see cref="TemplateValuesCiphertext"/>.
    /// </summary>
    public string TemplateSecretsJson { get; private set; } = EmptyObject;

    /// <summary>
    /// Template applications: <c>ISecretProtector</c> ciphertext (purpose <c>docker-template-values</c>) of the JSON object
    /// input name → value of the secret inputs typed or generated (no workspace secret); null when there are none.
    /// </summary>
    public string? TemplateValuesCiphertext { get; private set; }

    /// <summary>Records the template, its version and the inputs a save rendered the compose file from.</summary>
    public void SetTemplate(string template, int version, string inputsJson, string templateSecretsJson, string? templateValuesCiphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(template.Length, TemplateMaxLength, nameof(template));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputsJson.Length, InputsJsonMaxLength, nameof(inputsJson));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(templateSecretsJson.Length, TemplateSecretsJsonMaxLength, nameof(templateSecretsJson));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(templateValuesCiphertext?.Length ?? 0, TemplateValuesCiphertextMaxLength,
            nameof(templateValuesCiphertext));
        TemplateValuesCiphertext = templateValuesCiphertext;
        Template = template;
        TemplateVersion = version;
        InputsJson = inputsJson;
        TemplateSecretsJson = templateSecretsJson;
    }

    /// <summary>Template applications: memory limit of each container in MiB; null = no limit.</summary>
    public int? MemoryLimitMib { get; private set; }

    /// <summary>Template applications: CPU limit of each container in thousandths of a core; null = no limit.</summary>
    public int? CpuLimitMillicores { get; private set; }

    /// <summary>Template applications: soft memory limit (applied under memory pressure) in MiB; null = none.</summary>
    public int? MemoryReservationMib { get; private set; }

    /// <summary>Template applications: swap on top of the memory limit in MiB (0 = none, <see cref="UnlimitedSwap"/>); null = Docker's default.</summary>
    public int? MemorySwapMib { get; private set; }

    /// <summary>Template applications: relative CPU weight (Docker's default 1024); null = default.</summary>
    public int? CpuShares { get; private set; }

    /// <summary>Template applications: the cores the containers may run on (<c>0-3,5</c>); null = any.</summary>
    public string? Cpuset { get; private set; }

    public static bool IsValidMemoryLimit(int? mib) => mib is null or (>= MinMemoryLimitMib and <= MaxMemoryLimitMib);

    public static bool IsValidSwap(int? mib) => mib is null or UnlimitedSwap or (>= 0 and <= MaxMemoryLimitMib);

    public static bool IsValidCpuShares(int? shares) => shares is null or (>= MinCpuShares and <= MaxCpuShares);

    /// <summary>Numbers and ascending ranges, comma separated (<c>0-3,5</c>), at most <see cref="CpusetMaxLength"/> characters.</summary>
    public static bool IsValidCpuset(string? cpuset)
    {
        if (cpuset is null) return true;
        if (cpuset.Length is 0 or > CpusetMaxLength || !CpusetRegex().IsMatch(cpuset)) return false;
        foreach (var part in cpuset.Split(','))
        {
            var bounds = part.Split('-');
            if (bounds.Length == 2 && int.Parse(bounds[0], System.Globalization.CultureInfo.InvariantCulture)
                > int.Parse(bounds[1], System.Globalization.CultureInfo.InvariantCulture))
                return false;
        }
        return true;
    }

    [GeneratedRegex(@"^\d{1,4}(-\d{1,4})?(,\d{1,4}(-\d{1,4})?)*$")]
    private static partial Regex CpusetRegex();

    public static bool IsValidCpuLimit(int? millicores) =>
        millicores is null || millicores is >= MinCpuLimitMillicores and <= MaxCpuLimitMillicores && millicores % CpuLimitStepMillicores == 0;

    /// <summary>Records the limits a save rendered the compose file with (template applications only).</summary>
    public void SetLimits(int? memoryLimitMib, int? cpuLimitMillicores, int? memoryReservationMib = null, int? memorySwapMib = null,
        int? cpuShares = null, string? cpuset = null)
    {
        var any = memoryLimitMib is not null || cpuLimitMillicores is not null || memoryReservationMib is not null || memorySwapMib is not null
                  || cpuShares is not null || cpuset is not null;
        if (Template is null && any) throw new InvalidOperationException("Only template applications have resource limits.");
        if (!IsValidMemoryLimit(memoryLimitMib)) throw new ArgumentOutOfRangeException(nameof(memoryLimitMib));
        if (!IsValidCpuLimit(cpuLimitMillicores)) throw new ArgumentOutOfRangeException(nameof(cpuLimitMillicores));
        if (!IsValidMemoryLimit(memoryReservationMib) || memoryReservationMib > memoryLimitMib)
            throw new ArgumentOutOfRangeException(nameof(memoryReservationMib));
        if (!IsValidSwap(memorySwapMib) || memorySwapMib is not null && memoryLimitMib is null)
            throw new ArgumentOutOfRangeException(nameof(memorySwapMib));
        if (!IsValidCpuShares(cpuShares)) throw new ArgumentOutOfRangeException(nameof(cpuShares));
        if (!IsValidCpuset(cpuset)) throw new ArgumentOutOfRangeException(nameof(cpuset));
        MemoryLimitMib = memoryLimitMib;
        CpuLimitMillicores = cpuLimitMillicores;
        MemoryReservationMib = memoryReservationMib;
        MemorySwapMib = memorySwapMib;
        CpuShares = cpuShares;
        Cpuset = cpuset;
    }

    /// <summary>JSON list of the workspace secret names the compose file references (names, not values).</summary>
    public string SecretRefsJson { get; private set; } = EmptyList;

    /// <summary>JSON list of the workspace variable names the compose file references.</summary>
    public string VariableRefsJson { get; private set; } = EmptyList;

    /// <summary>The attached variable groups by position (link rows).</summary>
    public IReadOnlyList<DockerAppVariableGroup> VariableGroups => _variableGroups;

    /// <summary>The attached variable groups in resolution order (the last one wins for a name).</summary>
    public IReadOnlyList<Guid> VariableGroupIds() => [.. _variableGroups.OrderBy(g => g.Position).Select(g => g.GroupId)];

    public IReadOnlyList<string> SecretRefs() => App.ReadNames(SecretRefsJson);

    public IReadOnlyList<string> VariableRefs() => App.ReadNames(VariableRefsJson);

    /// <summary>Replaces the attached groups: 1 to <see cref="App.MaxVariableGroups"/>, no duplicates, in resolution order.</summary>
    public void SetVariableGroups(IReadOnlyList<Guid> groupIds)
    {
        ArgumentOutOfRangeException.ThrowIfZero(groupIds.Count, nameof(groupIds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(groupIds.Count, App.MaxVariableGroups, nameof(groupIds));
        if (groupIds.Distinct().Count() != groupIds.Count) throw new ArgumentException("Variable groups must not repeat.", nameof(groupIds));
        if (VariableGroupIds().SequenceEqual(groupIds)) return;
        _variableGroups.Clear();
        for (var i = 0; i < groupIds.Count; i++) _variableGroups.Add(new DockerAppVariableGroup(WorkspaceId, Id, groupIds[i], i));
    }

    /// <summary>Records the names the compose file references (at most <see cref="App.MaxSecretNames"/>, checked by the validator).</summary>
    public void SetSecretRefs(IReadOnlyList<string> names)
    {
        if (!App.FitsSecretNames(names)) throw new ArgumentOutOfRangeException(nameof(names), "Too many secret names.");
        SecretRefsJson = System.Text.Json.JsonSerializer.Serialize(names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>As <see cref="SetSecretRefs"/>, for variables.</summary>
    public void SetVariableRefs(IReadOnlyList<string> names)
    {
        if (!App.FitsSecretNames(names)) throw new ArgumentOutOfRangeException(nameof(names), "Too many variable names.");
        VariableRefsJson = System.Text.Json.JsonSerializer.Serialize(names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>The attached groups as a run snapshot (ordered JSON list of ids).</summary>
    public string VariableGroupIdsJson() => System.Text.Json.JsonSerializer.Serialize(VariableGroupIds());

    public static bool IsValidName(string? name) => name is { Length: > 0 and <= NameMaxLength } && NameRegex().IsMatch(name);

    /// <summary>
    /// A new user application's compose project: the name (cut to leave room, trailing '-' removed), '-' and
    /// <see cref="ComposeProjectSuffixLength"/> random lowercase letters or digits.
    /// </summary>
    public static string NewComposeProject(string name)
    {
        var room = ComposeProjectMaxLength - ComposeProjectSuffixLength - 1;
        var prefix = (name.Length <= room ? name : name[..room]).TrimEnd('-');
        return $"{prefix}-{System.Security.Cryptography.RandomNumberGenerator.GetString(ComposeProjectSuffixAlphabet, ComposeProjectSuffixLength)}";
    }

    public void Update(string composeCiphertext, int timeoutSeconds, string actor, DateTime now)
    {
        Apply(composeCiphertext, timeoutSeconds);
        ConfigVersion++;
        SetUpdatedBy(actor, now);
    }

    /// <summary>Labels the application with an environment (null = none); placement rules are checked by the service.</summary>
    public void SetEnvironment(Guid? environmentId)
    {
        if (environmentId == Guid.Empty) throw new ArgumentException("Use null for no environment.", nameof(environmentId));
        if (environmentId is not null && Role != DockerAppRole.App)
            throw new InvalidOperationException("System applications have no environment.");
        EnvironmentId = environmentId;
    }

    public void StartedRun(Guid runId) => LastRunId = runId;

    /// <param name="configVersion">The <see cref="ConfigVersion"/> the run was queued with.</param>
    public void RecordApply(int revision, int configVersion, DateTime now)
    {
        Revision = revision;
        Deployed = true;
        LastAppliedAt = now;
        AppliedConfigVersion = configVersion;
    }

    public void RecordUninstall() => Deployed = false;

    /// <summary>
    /// <see cref="DockerAppRole.Instance"/> only: the container runs, started by something else than TimeOps (install.sh), so
    /// its domains are routed (pending) without any apply.
    /// </summary>
    public void RecordExternal()
    {
        if (Role != DockerAppRole.Instance) throw new InvalidOperationException("Only the instance application runs without an apply.");
        Deployed = true;
    }

    /// <summary>Adds a domain: <see cref="DomainRouteStatus.Pending"/> when deployed (the route sync routes it), else inactive.</summary>
    public DockerAppDomain AddDomain(Hostname hostname, string path, bool stripPath, string service, int port, bool https, Guid? redirectToId,
        bool generated, string actor, DateTime now, bool hsts = false)
    {
        if (Role == DockerAppRole.Proxy) throw new InvalidOperationException("The proxy application has no domains.");
        if (_domains.Count >= MaxDomains) throw new InvalidOperationException($"At most {MaxDomains} domains per application.");
        if (redirectToId is { } target && _domains.All(d => d.Id != target)) throw new ArgumentException("Unknown redirect target.", nameof(redirectToId));
        var domain = new DockerAppDomain(WorkspaceId, Id, DockerHostId, hostname, path, stripPath, service, port, https, redirectToId, generated,
            RouteFor(), actor, now, hsts);
        _domains.Add(domain);
        return domain;
    }

    /// <summary>Changes a domain; every domain of the application goes back to pending (its route file is rebuilt).</summary>
    public void UpdateDomain(Guid domainId, Hostname hostname, string path, bool stripPath, string service, int port, bool https, Guid? redirectToId,
        string actor, DateTime now, bool hsts = false)
    {
        var domain = _domains.First(d => d.Id == domainId);
        if (redirectToId is { } target && _domains.All(d => d.Id != target)) throw new ArgumentException("Unknown redirect target.", nameof(redirectToId));
        domain.Update(hostname, path, stripPath, service, port, https, redirectToId, actor, now, hsts);
        MarkDomainsPending();
    }

    public void RemoveDomain(Guid domainId)
    {
        _domains.RemoveAll(d => d.Id == domainId);
        MarkDomainsPending();
    }

    /// <summary>Every domain to <see cref="DomainRouteStatus.Pending"/> when deployed (else inactive): the route sync rewrites the routes.</summary>
    public void MarkDomainsPending()
    {
        foreach (var domain in _domains) domain.MarkRoute(RouteFor());
    }

    private DomainRouteStatus RouteFor() => Deployed ? DomainRouteStatus.Pending : DomainRouteStatus.Inactive;

    public void RecordContainers(string containersJson, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(containersJson.Length, ContainersJsonMaxLength, nameof(containersJson));
        ContainersJson = containersJson;
        ContainersAt = now;
    }

    private void Apply(string composeCiphertext, int timeoutSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(composeCiphertext);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(composeCiphertext.Length, ComposeCiphertextMaxLength, nameof(composeCiphertext));
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutSeconds, MinTimeoutSeconds, nameof(timeoutSeconds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutSeconds, MaxTimeoutSeconds, nameof(timeoutSeconds));
        ComposeCiphertext = composeCiphertext;
        TimeoutSeconds = timeoutSeconds;
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex NameRegex();
}

public enum DockerAppRole
{
    /// <summary>A user's application.</summary>
    App,

    /// <summary>The Docker host's proxy (Traefik), created from the <c>timeops-proxy</c> system template.</summary>
    Proxy,

    /// <summary>
    /// TimeOps itself (the compose project <c>timeops</c> started by install.sh), so the proxy can give it a domain (spec
    /// 2026-12-07-instance-domain-design). Never applied, planned or uninstalled by TimeOps.
    /// </summary>
    Instance,
}

/// <summary>A variable group attached to a Docker application, at a position (resolution order).</summary>
public sealed class DockerAppVariableGroup
{
    internal DockerAppVariableGroup(Guid workspaceId, Guid dockerAppId, Guid groupId, int position)
    {
        Id = Guid.CreateVersion7();
        WorkspaceId = workspaceId;
        DockerAppId = dockerAppId;
        GroupId = groupId;
        Position = position;
    }

    private DockerAppVariableGroup()
    {
    }

    public Guid Id { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public Guid DockerAppId { get; private set; }

    public Guid GroupId { get; private set; }

    public int Position { get; private set; }
}

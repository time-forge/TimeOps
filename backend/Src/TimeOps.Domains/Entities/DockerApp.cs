using System.Text.RegularExpressions;
using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A Docker Compose application on a <see cref="DockerHost"/> (C# <c>DockerApp</c>, table <c>docker_applications</c>).
/// The name is the compose project name and never changes. The compose file is stored only as
/// <c>ISecretProtector</c> ciphertext (purpose <c>docker-compose</c>); each run copies it.
/// </summary>
public sealed partial class DockerApp : AggregateRoot
{
    /// <summary>A DNS label: the compose project name on the host.</summary>
    public const int NameMaxLength = 63;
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

    private readonly List<DockerAppSecretGroup> _secretGroups = [];

    public DockerApp(Guid workspaceId, Guid dockerHostId, string name, string composeCiphertext, int timeoutSeconds, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (dockerHostId == Guid.Empty) throw new ArgumentException("Docker host id is required.", nameof(dockerHostId));
        if (!IsValidName(name)) throw new ArgumentException("The name must be a lowercase DNS label.", nameof(name));
        WorkspaceId = workspaceId;
        DockerHostId = dockerHostId;
        Name = name;
        ContainersJson = EmptyList;
        SecretRefsJson = EmptyList;
        Apply(composeCiphertext, timeoutSeconds);
        _secretGroups.Add(new DockerAppSecretGroup(workspaceId, Id, workspaceId, 0)); // the default group's id is the workspace id
    }

    private DockerApp()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid DockerHostId { get; private set; }

    public string Name { get; private set; } = null!;

    public string ComposeCiphertext { get; private set; } = null!;

    /// <summary>How long <c>compose up --wait</c> waits for the services.</summary>
    public int TimeoutSeconds { get; private set; }

    /// <summary>Increments on each successful apply.</summary>
    public int Revision { get; private set; }

    /// <summary>True after a successful apply, false after a successful uninstall.</summary>
    public bool Deployed { get; private set; }

    public DateTime? LastAppliedAt { get; private set; }

    public Guid? LastRunId { get; private set; }

    public string ContainersJson { get; private set; } = EmptyList;

    public DateTime? ContainersAt { get; private set; }

    /// <summary>JSON list of the workspace secret names the compose file references (names, not values).</summary>
    public string SecretRefsJson { get; private set; } = EmptyList;

    /// <summary>The attached secret groups by position (link rows).</summary>
    public IReadOnlyList<DockerAppSecretGroup> SecretGroups => _secretGroups;

    /// <summary>The attached secret groups in resolution order (the last one wins for a name).</summary>
    public IReadOnlyList<Guid> SecretGroupIds() => [.. _secretGroups.OrderBy(g => g.Position).Select(g => g.GroupId)];

    public IReadOnlyList<string> SecretRefs() => App.ReadNames(SecretRefsJson);

    /// <summary>Replaces the attached groups: 1 to <see cref="App.MaxSecretGroups"/>, no duplicates, in resolution order.</summary>
    public void SetSecretGroups(IReadOnlyList<Guid> groupIds)
    {
        ArgumentOutOfRangeException.ThrowIfZero(groupIds.Count, nameof(groupIds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(groupIds.Count, App.MaxSecretGroups, nameof(groupIds));
        if (groupIds.Distinct().Count() != groupIds.Count) throw new ArgumentException("Secret groups must not repeat.", nameof(groupIds));
        if (SecretGroupIds().SequenceEqual(groupIds)) return;
        _secretGroups.Clear();
        for (var i = 0; i < groupIds.Count; i++) _secretGroups.Add(new DockerAppSecretGroup(WorkspaceId, Id, groupIds[i], i));
    }

    /// <summary>Records the names the compose file references (at most <see cref="App.MaxSecretNames"/>, checked by the validator).</summary>
    public void SetSecretRefs(IReadOnlyList<string> names)
    {
        if (!App.FitsSecretNames(names)) throw new ArgumentOutOfRangeException(nameof(names), "Too many secret names.");
        SecretRefsJson = System.Text.Json.JsonSerializer.Serialize(names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>The attached groups as a run snapshot (ordered JSON list of ids).</summary>
    public string SecretGroupIdsJson() => System.Text.Json.JsonSerializer.Serialize(SecretGroupIds());

    public static bool IsValidName(string? name) => name is { Length: > 0 and <= NameMaxLength } && NameRegex().IsMatch(name);

    public void Update(string composeCiphertext, int timeoutSeconds, string actor, DateTime now)
    {
        Apply(composeCiphertext, timeoutSeconds);
        SetUpdatedBy(actor, now);
    }

    public void StartedRun(Guid runId) => LastRunId = runId;

    public void RecordApply(int revision, DateTime now)
    {
        Revision = revision;
        Deployed = true;
        LastAppliedAt = now;
    }

    public void RecordUninstall() => Deployed = false;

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

/// <summary>A secret group attached to a Docker application, at a position (resolution order).</summary>
public sealed class DockerAppSecretGroup
{
    internal DockerAppSecretGroup(Guid workspaceId, Guid dockerAppId, Guid groupId, int position)
    {
        Id = Guid.CreateVersion7();
        WorkspaceId = workspaceId;
        DockerAppId = dockerAppId;
        GroupId = groupId;
        Position = position;
    }

    private DockerAppSecretGroup()
    {
    }

    public Guid Id { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public Guid DockerAppId { get; private set; }

    public Guid GroupId { get; private set; }

    public int Position { get; private set; }
}

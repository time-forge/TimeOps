using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum AppSourceType
{
    /// <summary>A chart from a Helm repository (repo URL + chart + version).</summary>
    HelmRepo,

    /// <summary>A chart from an OCI registry (<c>oci://…</c> + version).</summary>
    Oci,

    /// <summary>Plain multi-document YAML stored on the application.</summary>
    Yaml,

    /// <summary>A Helm chart or a YAML directory in a connected Git repository (path + revision), fetched by every run.</summary>
    Git,
}

/// <summary>
/// The Git source of an application: a connected repository, a path in it (null = root), a revision (branch, tag, ref or
/// full SHA) and value files relative to the path (Helm charts only), in order.
/// </summary>
public sealed record AppGitSource(Guid RepositoryId, string? Path, string Revision, IReadOnlyList<string> ValueFiles);

/// <summary>
/// What a run deploys, copied onto the run when it starts (the worker runs the copy). YAML and values are
/// <c>ISecretProtector</c> ciphertext (they may hold secrets); the run copies them as is.
/// </summary>
/// <param name="VariableGroupIdsJson">Ordered JSON list of the variable groups secrets resolve from; <c>[]</c> = the workspace's default group.</param>
/// <param name="SourceRevision">Git only: what the run fetches (a run started from another run pins that run's commit).</param>
public sealed record AppSnapshot(AppSourceType SourceType, string? RepoUrl, string? Chart, string? Version, string? ValuesCiphertext,
    string? YamlCiphertext, string? ManagedSecretName = null, string ManagedSecretKeysJson = App.EmptyList,
    string VariableGroupIdsJson = App.EmptyList, Guid? SourceRepositoryId = null, string? SourcePath = null, string? SourceRevision = null,
    string ValueFilesJson = App.EmptyList);

/// <summary>
/// An application (the usual GitOps term; C# <c>App</c> to avoid clashing with the <c>TimeOps.Application</c> namespace): a
/// chart or YAML installed into one namespace of one cluster. Name and namespace identify its objects and never change.
/// </summary>
public sealed class App : AggregateRoot
{
    /// <summary>Helm release-name limit (DNS-1123 label, 53 characters).</summary>
    public const int NameMaxLength = 53;
    public const int NamespaceMaxLength = 63;
    public const int RepoUrlMaxLength = 500;
    public const int ChartMaxLength = 200;
    public const int VersionMaxLength = 100;
    /// <summary>Helm values limit in UTF-8 bytes (bytes, not characters: the ciphertext grows with the bytes).</summary>
    public const int ValuesMaxBytes = 64000;
    /// <summary>YAML source limit in UTF-8 bytes.</summary>
    public const int YamlMaxBytes = 64000;
    /// <summary>Ciphertext of the largest YAML / values (base64 of the bytes plus the Data Protection header).</summary>
    public const int SourceCiphertextMaxLength = 90000;
    public const int InventoryMaxLength = 256000;
    public const int DefaultTimeoutSeconds = 300;
    public const int MinTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 3600;
    public const string EmptyInventory = "[]";
    public const string EmptyList = "[]";
    /// <summary>JSON list of referenced secret names / managed Secret keys (names ≤ 100 characters).</summary>
    public const int SecretNamesJsonMaxLength = 4000;
    /// <summary>Kubernetes object name limit (DNS-1123 subdomain).</summary>
    public const int ManagedSecretNameMaxLength = 253;

    /// <summary>Most workspace secret names one application may reference (source + managed Secret).</summary>
    public const int MaxSecretNames = 100;

    /// <summary>Most variable groups one application attaches.</summary>
    public const int MaxVariableGroups = 20;

    /// <summary>JSON list of <see cref="MaxVariableGroups"/> group ids.</summary>
    public const int VariableGroupIdsJsonMaxLength = 1000;

    /// <summary>Git source: path in the repository (same rule as the source engine's sub-path).</summary>
    public const int SourcePathMaxLength = 500;

    /// <summary>Git source: branch, tag, ref or full SHA as entered.</summary>
    public const int SourceRevisionMaxLength = 255;

    public const string DefaultSourceRevision = "HEAD";

    /// <summary>Most value files one Git source applies; each path ≤ <see cref="SourcePathMaxLength"/>.</summary>
    public const int MaxValueFiles = 20;

    public const int ValueFilesJsonMaxLength = 4000;

    private readonly List<AppVariableGroup> _variableGroups = [];

    public App(Guid workspaceId, Guid clusterId, string name, string @namespace, AppSourceType sourceType, string? repoUrl,
        string? chart, string? version, string? yamlCiphertext, string? valuesCiphertext, bool adoptExisting, bool overwriteSecrets,
        int timeoutSeconds, string createdBy, DateTime now, AppGitSource? git = null)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (clusterId == Guid.Empty) throw new ArgumentException("Cluster id is required.", nameof(clusterId));
        WorkspaceId = workspaceId;
        ClusterId = clusterId;
        Name = Required(name, NameMaxLength, nameof(name));
        Namespace = Required(@namespace, NamespaceMaxLength, nameof(@namespace));
        ApplySettings(sourceType, repoUrl, chart, version, yamlCiphertext, valuesCiphertext, adoptExisting, overwriteSecrets, timeoutSeconds, git);
        InventoryJson = EmptyInventory;
        SecretRefsJson = EmptyList;
        RenderedSecretRefsJson = EmptyList;
        ManagedSecretKeysJson = EmptyList;
        VariableRefsJson = EmptyList;
        RenderedVariableRefsJson = EmptyList;
        _variableGroups.Add(new AppVariableGroup(workspaceId, Id, workspaceId, 0));   // the default group's id is the workspace id
    }

    private App()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid ClusterId { get; private set; }

    /// <summary>
    /// The stage it belongs to (<see cref="AppEnvironment"/>), null = none. A label, not part of the snapshot: deleting
    /// the environment sets it back to null.
    /// </summary>
    public Guid? EnvironmentId { get; private set; }

    public string Name { get; private set; } = null!;

    public string Namespace { get; private set; } = null!;

    public AppSourceType SourceType { get; private set; }

    public string? RepoUrl { get; private set; }

    public string? Chart { get; private set; }

    public string? Version { get; private set; }

    /// <summary>The manifests (for <see cref="AppSourceType.Yaml"/>) as <c>ISecretProtector</c> ciphertext (purpose <c>app-yaml</c>).</summary>
    public string? YamlCiphertext { get; private set; }

    /// <summary>Helm values as <c>ISecretProtector</c> ciphertext (purpose <c>app-values</c>); decrypted for the UI and the renderer only.</summary>
    public string? ValuesCiphertext { get; private set; }

    /// <summary>Take over existing objects that no application manages (otherwise they are conflicts).</summary>
    public bool AdoptExisting { get; private set; }

    /// <summary>Apply rendered Secret data as is (otherwise existing keys keep the cluster's value).</summary>
    public bool OverwriteSecrets { get; private set; }

    public int TimeoutSeconds { get; private set; }

    /// <summary>Increments on each successful apply.</summary>
    public int Revision { get; private set; }

    /// <summary>JSON list of the objects TimeOps owns in the cluster (prune / uninstall set).</summary>
    public string InventoryJson { get; private set; } = null!;

    public int InventoryCount { get; private set; }

    public Guid? LastRunId { get; private set; }

    /// <summary>JSON list of the secret names the source references (placeholders and managed Secret keys); names are not secret.</summary>
    public string SecretRefsJson { get; private set; } = EmptyList;

    /// <summary>
    /// JSON list of the secret names only the rendered manifests reference (a chart's own values or templates), as found by
    /// the last successful apply: unknown when the application is saved, since the chart is rendered only by a run.
    /// </summary>
    public string RenderedSecretRefsJson { get; private set; } = EmptyList;

    /// <summary>JSON list of the workspace variable names the source references.</summary>
    public string VariableRefsJson { get; private set; } = EmptyList;

    /// <summary>As <see cref="RenderedSecretRefsJson"/>, for variables.</summary>
    public string RenderedVariableRefsJson { get; private set; } = EmptyList;

    /// <summary>Name of the Secret TimeOps renders from <see cref="ManagedSecretKeysJson"/>; null = none.</summary>
    public string? ManagedSecretName { get; private set; }

    /// <summary>JSON list of the workspace secrets the managed Secret holds (keys = names).</summary>
    public string ManagedSecretKeysJson { get; private set; } = EmptyList;

    public DateTime? LastAppliedAt { get; private set; }

    /// <summary>Git source: the connected repository (<c>source_repositories</c>).</summary>
    public Guid? SourceRepositoryId { get; private set; }

    /// <summary>Git source: path in the repository; null = its root.</summary>
    public string? SourcePath { get; private set; }

    /// <summary>Git source: the revision every run fetches.</summary>
    public string? SourceRevision { get; private set; }

    /// <summary>Git source: JSON list of value files relative to <see cref="SourcePath"/>, applied in order before the values.</summary>
    public string ValueFilesJson { get; private set; } = EmptyList;

    public IReadOnlyList<string> ValueFiles() => ReadNames(ValueFilesJson);

    /// <summary>The attached variable groups by position (link rows).</summary>
    public IReadOnlyList<AppVariableGroup> VariableGroups => _variableGroups;

    /// <summary>The attached variable groups in resolution order (the last one wins for a name).</summary>
    public IReadOnlyList<Guid> VariableGroupIds() => [.. _variableGroups.OrderBy(g => g.Position).Select(g => g.GroupId)];

    /// <summary>Replaces the attached groups: 1 to <see cref="MaxVariableGroups"/>, no duplicates, in resolution order.</summary>
    public void SetVariableGroups(IReadOnlyList<Guid> groupIds)
    {
        ArgumentOutOfRangeException.ThrowIfZero(groupIds.Count, nameof(groupIds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(groupIds.Count, MaxVariableGroups, nameof(groupIds));
        if (groupIds.Distinct().Count() != groupIds.Count) throw new ArgumentException("Variable groups must not repeat.", nameof(groupIds));
        if (VariableGroupIds().SequenceEqual(groupIds)) return;
        _variableGroups.Clear();
        for (var i = 0; i < groupIds.Count; i++) _variableGroups.Add(new AppVariableGroup(WorkspaceId, Id, groupIds[i], i));
    }

    /// <summary>Labels the application with an environment (null = none); placement rules are checked by the service.</summary>
    public void SetEnvironment(Guid? environmentId)
    {
        if (environmentId == Guid.Empty) throw new ArgumentException("Use null for no environment.", nameof(environmentId));
        EnvironmentId = environmentId;
    }

    public AppSnapshot Snapshot() => new(SourceType, RepoUrl, Chart, Version, ValuesCiphertext, YamlCiphertext, ManagedSecretName, ManagedSecretKeysJson,
        WriteIds(VariableGroupIds()), SourceRepositoryId, SourcePath, SourceRevision, ValueFilesJson);

    /// <summary>A snapshot's group ids; <c>[]</c> (runs from before variable groups) = the default group.</summary>
    public static IReadOnlyList<Guid> ReadVariableGroupIds(string? json, Guid workspaceId)
    {
        var ids = string.IsNullOrEmpty(json) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        return ids.Count == 0 ? [workspaceId] : ids;
    }

    private static string WriteIds(IReadOnlyList<Guid> ids) => System.Text.Json.JsonSerializer.Serialize(ids);

    /// <summary>Every secret name the application uses: the source's and the ones its last successful apply found in the render.</summary>
    public IReadOnlyList<string> SecretRefs() =>
        [.. ReadNames(SecretRefsJson).Union(ReadNames(RenderedSecretRefsJson), StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Every variable name the application uses: the source's and the ones its last successful apply found in the render.</summary>
    public IReadOnlyList<string> VariableRefs() =>
        [.. ReadNames(VariableRefsJson).Union(ReadNames(RenderedVariableRefsJson), StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Records the variables the source references (at most <see cref="MaxSecretNames"/>, checked by the validator).</summary>
    public void SetVariableRefs(IReadOnlyList<string> names) => VariableRefsJson = WriteNames(names);

    public IReadOnlyList<string> ManagedSecretKeys() => ReadNames(ManagedSecretKeysJson);

    /// <summary>Records what the source references and the managed Secret (none when <paramref name="managedSecretKeys"/> is empty).</summary>
    public void SetSecrets(IReadOnlyList<string> refs, string? managedSecretName, IReadOnlyList<string> managedSecretKeys)
    {
        SecretRefsJson = WriteNames(refs);
        ManagedSecretKeysJson = WriteNames(managedSecretKeys);
        if (managedSecretKeys.Count == 0)
        {
            ManagedSecretName = null;
            return;
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(managedSecretName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(managedSecretName.Length, ManagedSecretNameMaxLength, nameof(managedSecretName));
        ManagedSecretName = managedSecretName;
    }

    /// <summary>True when <paramref name="names"/> fit <see cref="MaxSecretNames"/> and the stored JSON (validators check this first).</summary>
    public static bool FitsSecretNames(IEnumerable<string> names)
    {
        var distinct = names.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count <= MaxSecretNames
               && System.Text.Json.JsonSerializer.Serialize(distinct).Length <= SecretNamesJsonMaxLength;
    }

    internal static IReadOnlyList<string> ReadNames(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? [];

    private static string WriteNames(IReadOnlyList<string> names)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(json.Length, SecretNamesJsonMaxLength, nameof(names));
        return json;
    }

    public void Update(AppSourceType sourceType, string? repoUrl, string? chart, string? version, string? yamlCiphertext, string? valuesCiphertext,
        bool adoptExisting, bool overwriteSecrets, int timeoutSeconds, string actor, DateTime now, AppGitSource? git = null)
    {
        ApplySettings(sourceType, repoUrl, chart, version, yamlCiphertext, valuesCiphertext, adoptExisting, overwriteSecrets, timeoutSeconds, git);
        SetUpdatedBy(actor, now);
    }

    public void StartedRun(Guid runId) => LastRunId = runId;

    /// <summary>A successful apply found these names in the rendered manifests (and not in the source).</summary>
    public void RecordRenderedSecretRefs(IReadOnlyList<string> names) => RenderedSecretRefsJson = WriteNames(names);

    /// <summary>As <see cref="RecordRenderedSecretRefs"/>, for variables.</summary>
    public void RecordRenderedVariableRefs(IReadOnlyList<string> names) => RenderedVariableRefsJson = WriteNames(names);

    /// <summary>A successful apply wrote <paramref name="revision"/>; the inventory is what the application now owns.</summary>
    public void RecordApply(int revision, string inventoryJson, int inventoryCount, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(revision, Revision, nameof(revision));
        RecordInventory(inventoryJson, inventoryCount);
        Revision = revision;
        LastAppliedAt = now;
    }

    /// <summary>A failed apply or uninstall leaves this inventory (previous ∪ what it already applied, or what is left).</summary>
    public void RecordInventory(string inventoryJson, int inventoryCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inventoryJson);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inventoryJson.Length, InventoryMaxLength, nameof(inventoryJson));
        ArgumentOutOfRangeException.ThrowIfNegative(inventoryCount);
        InventoryJson = inventoryJson;
        InventoryCount = inventoryCount;
    }

    private void ApplySettings(AppSourceType sourceType, string? repoUrl, string? chart, string? version, string? yamlCiphertext, string? valuesCiphertext,
        bool adoptExisting, bool overwriteSecrets, int timeoutSeconds, AppGitSource? git)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutSeconds, MinTimeoutSeconds, nameof(timeoutSeconds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutSeconds, MaxTimeoutSeconds, nameof(timeoutSeconds));
        SourceType = sourceType;
        ApplyGit(sourceType == AppSourceType.Git ? git ?? throw new ArgumentNullException(nameof(git)) : null);
        if (sourceType == AppSourceType.Git)
        {
            RepoUrl = Chart = Version = null;
            YamlCiphertext = null;
        }
        else if (sourceType == AppSourceType.Yaml)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(yamlCiphertext, nameof(yamlCiphertext));
            YamlCiphertext = Ciphertext(yamlCiphertext, nameof(yamlCiphertext));
            RepoUrl = Chart = Version = null;
        }
        else
        {
            RepoUrl = Required(repoUrl ?? "", RepoUrlMaxLength, nameof(repoUrl));
            Chart = sourceType == AppSourceType.Oci ? Optional(chart, ChartMaxLength, nameof(chart)) : Required(chart ?? "", ChartMaxLength, nameof(chart));
            Version = Required(version ?? "", VersionMaxLength, nameof(version));
            YamlCiphertext = null;
        }
        ValuesCiphertext = Ciphertext(valuesCiphertext, nameof(valuesCiphertext));
        AdoptExisting = adoptExisting;
        OverwriteSecrets = overwriteSecrets;
        TimeoutSeconds = timeoutSeconds;
    }

    /// <summary>Stores a Git source, or clears it (null) for the other source types.</summary>
    private void ApplyGit(AppGitSource? git)
    {
        if (git is null)
        {
            SourceRepositoryId = null;
            SourcePath = SourceRevision = null;
            ValueFilesJson = EmptyList;
            return;
        }
        if (git.RepositoryId == Guid.Empty) throw new ArgumentException("A repository is required.", nameof(git));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(git.ValueFiles.Count, MaxValueFiles, nameof(git));
        if (git.ValueFiles.Any(f => string.IsNullOrWhiteSpace(f) || f.Trim().Length > SourcePathMaxLength))
            throw new ArgumentException("Invalid value file.", nameof(git));
        var files = System.Text.Json.JsonSerializer.Serialize(git.ValueFiles.Select(f => f.Trim()));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(files.Length, ValueFilesJsonMaxLength, nameof(git));
        SourceRepositoryId = git.RepositoryId;
        SourcePath = Optional(git.Path, SourcePathMaxLength, nameof(git));
        SourceRevision = Optional(git.Revision, SourceRevisionMaxLength, nameof(git)) ?? DefaultSourceRevision;
        ValueFilesJson = files;
    }

    private static string? Ciphertext(string? value, string name)
    {
        if (string.IsNullOrEmpty(value)) return null;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, SourceCiphertextMaxLength, name);
        return value;
    }

    private static string Required(string value, int max, string name)
    {
        var trimmed = value.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmed, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, max, name);
        return trimmed;
    }

    private static string? Optional(string? value, int max, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var result = value.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(result.Length, max, name);
        return result;
    }
}

/// <summary>An application's attached variable group and its position (0 = first; the last position wins for a name).</summary>
public sealed class AppVariableGroup
{
    internal AppVariableGroup(Guid workspaceId, Guid appId, Guid groupId, int position)
    {
        Id = Guid.CreateVersion7();
        WorkspaceId = workspaceId;
        AppId = appId;
        GroupId = groupId;
        Position = position;
    }

    private AppVariableGroup()
    {
    }

    /// <summary>Row id (a new row per change: links are replaced as a whole).</summary>
    public Guid Id { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public Guid AppId { get; private set; }

    public Guid GroupId { get; private set; }

    public int Position { get; private set; }
}

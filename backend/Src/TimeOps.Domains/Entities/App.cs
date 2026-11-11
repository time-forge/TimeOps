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
}

/// <summary>
/// What a run deploys, copied onto the run when it starts (the worker runs the copy). YAML and values are
/// <c>ISecretProtector</c> ciphertext (they may hold secrets); the run copies them as is.
/// </summary>
public sealed record AppSnapshot(AppSourceType SourceType, string? RepoUrl, string? Chart, string? Version, string? ValuesCiphertext,
    string? YamlCiphertext, string? ManagedSecretName = null, string ManagedSecretKeysJson = App.EmptyList);

/// <summary>
/// An application (Argo CD's term; C# <c>App</c> to avoid clashing with the <c>TimeOps.Application</c> namespace): a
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

    public App(Guid workspaceId, Guid clusterId, string name, string @namespace, AppSourceType sourceType, string? repoUrl,
        string? chart, string? version, string? yamlCiphertext, string? valuesCiphertext, bool adoptExisting, bool overwriteSecrets,
        int timeoutSeconds, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (clusterId == Guid.Empty) throw new ArgumentException("Cluster id is required.", nameof(clusterId));
        WorkspaceId = workspaceId;
        ClusterId = clusterId;
        Name = Required(name, NameMaxLength, nameof(name));
        Namespace = Required(@namespace, NamespaceMaxLength, nameof(@namespace));
        ApplySettings(sourceType, repoUrl, chart, version, yamlCiphertext, valuesCiphertext, adoptExisting, overwriteSecrets, timeoutSeconds);
        InventoryJson = EmptyInventory;
        SecretRefsJson = EmptyList;
        ManagedSecretKeysJson = EmptyList;
    }

    private App()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid ClusterId { get; private set; }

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

    /// <summary>Name of the Secret TimeOps renders from <see cref="ManagedSecretKeysJson"/>; null = none.</summary>
    public string? ManagedSecretName { get; private set; }

    /// <summary>JSON list of the workspace secrets the managed Secret holds (keys = names).</summary>
    public string ManagedSecretKeysJson { get; private set; } = EmptyList;

    public DateTime? LastAppliedAt { get; private set; }

    public AppSnapshot Snapshot() => new(SourceType, RepoUrl, Chart, Version, ValuesCiphertext, YamlCiphertext, ManagedSecretName, ManagedSecretKeysJson);

    public IReadOnlyList<string> SecretRefs() => ReadNames(SecretRefsJson);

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
        bool adoptExisting, bool overwriteSecrets, int timeoutSeconds, string actor, DateTime now)
    {
        ApplySettings(sourceType, repoUrl, chart, version, yamlCiphertext, valuesCiphertext, adoptExisting, overwriteSecrets, timeoutSeconds);
        SetUpdatedBy(actor, now);
    }

    public void StartedRun(Guid runId) => LastRunId = runId;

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
        bool adoptExisting, bool overwriteSecrets, int timeoutSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutSeconds, MinTimeoutSeconds, nameof(timeoutSeconds));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutSeconds, MaxTimeoutSeconds, nameof(timeoutSeconds));
        SourceType = sourceType;
        if (sourceType == AppSourceType.Yaml)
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

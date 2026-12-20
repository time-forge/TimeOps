using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A saved way to turn code into images (spec 2026-12-20-pipelines-design): the YAML file is the definition, its name
/// comes from the file's metadata. YAML holds names only, no secrets.
/// </summary>
public sealed class Pipeline : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int YamlMaxLength = 64_000;

    public Pipeline(Guid workspaceId, string name, string yaml, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        WorkspaceId = workspaceId;
        Apply(name, yaml);
    }

    private Pipeline()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    public string Yaml { get; private set; } = null!;

    /// <summary>The number of the newest run; 0 = never ran. Saved with the run that takes it.</summary>
    public int LastRunNumber { get; private set; }

    public void Update(string name, string yaml, string updatedBy, DateTime now)
    {
        Apply(name, yaml);
        SetUpdatedBy(updatedBy, now);
    }

    /// <summary>The number of the run being added.</summary>
    public int TakeRunNumber() => checked(++LastRunNumber);

    private void Apply(string name, string yaml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(yaml);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(yaml.Length, YamlMaxLength, nameof(yaml));
        Name = name;
        Yaml = yaml;
    }
}

using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A workspace's own profile (YAML), usually added from a template and then managed by the user; it never follows later
/// changes of that template. Name and description come from the YAML's metadata. YAML is code: it holds no secrets.
/// </summary>
public sealed class ProvisionProfile : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int YamlMaxLength = 64000;
    public const int ContentHashMaxLength = 32;
    public const int SourceTemplateMaxLength = 100;

    public ProvisionProfile(Guid workspaceId, string name, string description, string yaml, string contentHash, string? sourceTemplate,
        DateTime now)
        : base(createdBy: null, createdAt: now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (sourceTemplate is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceTemplate.Length, SourceTemplateMaxLength, nameof(sourceTemplate));
        WorkspaceId = workspaceId;
        SourceTemplate = sourceTemplate;
        Apply(name, description, yaml, contentHash);
    }

    private ProvisionProfile()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public string Yaml { get; private set; } = null!;

    public string ContentHash { get; private set; } = null!;

    public string? SourceTemplate { get; private set; }

    public void Update(string name, string description, string yaml, string contentHash, DateTime now)
    {
        Apply(name, description, yaml, contentHash);
        SetUpdatedBy(SystemActor, now);
    }

    private void Apply(string name, string description, string yaml, string contentHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(yaml);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(yaml.Length, YamlMaxLength, nameof(yaml));
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(contentHash.Length, ContentHashMaxLength, nameof(contentHash));
        Name = name;
        Description = description.Length > DescriptionMaxLength ? description[..DescriptionMaxLength] : description;
        Yaml = yaml;
        ContentHash = contentHash;
    }
}

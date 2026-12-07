using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A domain whose wildcard record (<c>*.apps.example.com</c>) points at a proxy, so applications get
/// <c>&lt;label&gt;.apps.example.com</c> without new DNS records (spec 2026-12-07-base-domains-design). Targets exactly
/// one Docker host now; <see cref="ClusterId"/> is for clusters later. Application domains made from it are plain
/// hostnames: nothing refers back to this row.
/// </summary>
public sealed class BaseDomain : AggregateRoot
{
    /// <summary>Room for one label in front: 253 − 63 − 1.</summary>
    public const int NameMaxLength = Hostname.MaxLength - Hostname.LabelMaxLength - 1;

    public BaseDomain(Guid workspaceId, Guid dockerHostId, Hostname name, bool isDefault, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (name.Value.Length > NameMaxLength) throw new ArgumentException($"Name is longer than {NameMaxLength} characters.", nameof(name));
        if (name.IsSslip) throw new ArgumentException("A base domain cannot be an sslip.io name.", nameof(name));
        WorkspaceId = workspaceId;
        DockerHostId = dockerHostId;
        Name = name.Value;
        IsDefault = isDefault;
        DnsStatus = DomainDnsStatus.NotChecked;
    }

    private BaseDomain()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>The Docker host whose proxy the wildcard points at (set exactly when <see cref="ClusterId"/> is not).</summary>
    public Guid? DockerHostId { get; private set; }

    /// <summary>Reserved for clusters (their ingress); never set yet.</summary>
    public Guid? ClusterId { get; private set; }

    /// <summary>The suffix, e.g. <c>apps.example.com</c> (a valid <see cref="Hostname"/>).</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Offered first in the Add domain dialog and used by "Generate domain"; at most one per target.</summary>
    public bool IsDefault { get; private set; }

    /// <summary>The wildcard check: a random label under <see cref="Name"/> against the target's addresses.</summary>
    public DomainDnsStatus DnsStatus { get; private set; }

    /// <summary>JSON list of the addresses the random label resolved to (<see cref="DockerAppDomain.DnsAddressesMaxLength"/>).</summary>
    public string? DnsAddressesJson { get; private set; }

    public DateTime? DnsCheckedAt { get; private set; }

    /// <summary>The name an application gets under this base domain.</summary>
    public bool TryMakeHostname(string label, out Hostname host, out string? problem) =>
        Hostname.TryParse(label + "." + Name, out host, out problem);

    public void SetDefault(bool isDefault, string actor, DateTime now)
    {
        if (IsDefault == isDefault) return;
        IsDefault = isDefault;
        SetUpdatedBy(actor, now);
    }

    public void RecordDns(DomainDnsStatus status, string addressesJson, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(addressesJson.Length, DockerAppDomain.DnsAddressesMaxLength, nameof(addressesJson));
        DnsStatus = status;
        DnsAddressesJson = addressesJson;
        DnsCheckedAt = now;
    }
}

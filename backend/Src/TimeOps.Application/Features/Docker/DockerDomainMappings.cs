using System.Text.Json;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.DomainNames;
using TimeOps.Domains.Entities;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using ContractCert = TimeOps.Contracts.Docker.DomainCertStatus;
using ContractDns = TimeOps.Contracts.Docker.DomainDnsStatus;
using ContractRoute = TimeOps.Contracts.Docker.DomainRouteStatus;

namespace TimeOps.Application.Features.Docker;

public static class DockerDomainMappings
{
    private const string ServicesKey = "services";

    /// <param name="now">For the renewal check (<see cref="DockerAppDomain.IsRenewalOverdue"/>).</param>
    public static DockerDomainResponse ToResponse(this DockerAppDomain d, DateTime now, IReadOnlyList<string>? warnings = null) =>
        new(d.Id, d.Hostname, d.Path, d.StripPath, d.Service, d.Port, d.Https, d.RedirectToId, d.Generated,
            Enum.Parse<ContractRoute>(d.RouteStatus.ToString()), d.RouteError, d.RouteSyncedAt,
            Enum.Parse<ContractDns>(d.DnsStatus.ToString()), ReadAddresses(d.DnsAddressesJson), d.DnsCheckedAt,
            Enum.Parse<ContractCert>(d.CertStatus.ToString()), d.CertNotAfter, d.CreatedAt, warnings ?? [],
            d.CertIssuer, d.CertError, CertificateHints.For(d.CertStatus, d.DnsStatus, d.CertError, d.IsRenewalOverdue(now)), d.CertCheckedAt, d.Hsts,
            d.CertRenewBy, d.IsRenewalOverdue(now));

    /// <summary>A row of the workspace's Domains page.</summary>
    public static DomainListItemResponse ToListItem(this DockerAppDomain d, string appName, string hostName, DateTime now) =>
        new(d.Id, d.Hostname, d.Path, DomainRuntimes.Docker, d.DockerAppId, appName, d.DockerHostId, hostName, d.Https, d.Generated,
            Enum.Parse<ContractRoute>(d.RouteStatus.ToString()), Enum.Parse<ContractDns>(d.DnsStatus.ToString()),
            Enum.Parse<ContractCert>(d.CertStatus.ToString()), d.CertIssuer, d.CertNotAfter, d.CertCheckedAt, d.CertError,
            CertificateHints.For(d.CertStatus, d.DnsStatus, d.CertError, d.IsRenewalOverdue(now)), d.CertRenewBy, d.IsRenewalOverdue(now));

    public static DockerProxyStateResponse ToResponse(this DockerProxyState state) =>
        new(state.Status, state.AppId, state.AppName, state.Version, state.CheckedAt);

    public static IReadOnlyList<string> ReadAddresses(string? json) =>
        string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<string>>(json) ?? [];

    /// <summary>JSON list for <see cref="DockerAppDomain.DnsAddressesMaxLength"/>: keeps the first addresses that fit.</summary>
    public static string WriteAddresses(IReadOnlyList<string> addresses)
    {
        var kept = addresses.ToList();
        var json = JsonSerializer.Serialize(kept);
        while (json.Length > DockerAppDomain.DnsAddressesMaxLength && kept.Count > 0)
        {
            kept.RemoveAt(kept.Count - 1);
            json = JsonSerializer.Serialize(kept);
        }
        return json;
    }

    /// <summary>The service names of a compose file (keys of <c>services</c>), in file order; empty when it is not readable.</summary>
    public static IReadOnlyList<string> ComposeServices(string? compose)
    {
        if (string.IsNullOrWhiteSpace(compose)) return [];
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(compose));
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root) return [];
            return root.Children.TryGetValue(new YamlScalarNode(ServicesKey), out var services) && services is YamlMappingNode map
                ? map.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? "").Where(k => k.Length > 0).ToList()
                : [];
        }
        catch (YamlException)
        {
            return [];
        }
    }
}

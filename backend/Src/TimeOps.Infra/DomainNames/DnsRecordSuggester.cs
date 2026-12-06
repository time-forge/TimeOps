using System.Text;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.DomainNames;

public sealed class DnsRecordSuggester : IDnsRecordSuggester
{
    private const string BindLineFormat = "{0}.\t300\tIN\t{1}\t{2}";
    private static readonly HashSet<DomainDnsStatus> Fine = [DomainDnsStatus.Ok, DomainDnsStatus.Proxied, DomainDnsStatus.Skipped];

    public IReadOnlyList<DnsRecordSuggestion> Suggest(IEnumerable<(Hostname Host, DomainDnsStatus Status)> domains, PublicAddresses expected)
    {
        var records = new List<DnsRecordSuggestion>();
        foreach (var host in domains.Where(d => !Fine.Contains(d.Status) && !d.Host.IsSslip).Select(d => d.Host.Value).Distinct(StringComparer.Ordinal))
        {
            if (expected.Ipv4 is { } v4) records.Add(new DnsRecordSuggestion(DnsRecordTypes.A, host, v4));
            if (expected.Ipv6 is { } v6) records.Add(new DnsRecordSuggestion(DnsRecordTypes.Aaaa, host, v6));
        }
        return records;
    }

    public string ToBind(IReadOnlyList<DnsRecordSuggestion> records)
    {
        var text = new StringBuilder();
        foreach (var r in records)
            text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, BindLineFormat, r.Name, r.Type, r.Value).Append('\n');
        return text.ToString();
    }
}

using System.Net;
using DnsClient;
using DnsClient.Protocol;
using TimeOps.Application.Abstractions;

namespace TimeOps.Infra.DomainNames;

/// <summary>A / AAAA lookups through explicit public resolvers (DnsClient), no cache, one try per server.</summary>
public sealed class DnsClientResolver : IDnsResolver
{
    public async Task<DnsAnswer> ResolveAsync(string hostname, IReadOnlyList<string> servers, TimeSpan budget, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(budget);
        var perServer = TimeSpan.FromTicks(Math.Max(budget.Ticks / Math.Max(servers.Count, 1), TimeSpan.FromMilliseconds(500).Ticks));
        foreach (var server in servers)
        {
            if (!IPAddress.TryParse(server, out var address)) continue;
            var client = new LookupClient(new LookupClientOptions(address)
            {
                UseCache = false,
                Retries = 0,
                Timeout = perServer,
                ThrowDnsErrors = false,
                ContinueOnDnsError = false,
            });
            try
            {
                var a = await client.QueryAsync(hostname, QueryType.A, cancellationToken: deadline.Token);
                var aaaa = await client.QueryAsync(hostname, QueryType.AAAA, cancellationToken: deadline.Token);
                // A server failure (SERVFAIL, refused) is not an answer: ask the next one. NXDOMAIN is (no records).
                if (Failed(a) || Failed(aaaa)) continue;
                return new DnsAnswer(
                    [.. a.Answers.OfType<ARecord>().Select(r => r.Address.ToString()).Distinct()],
                    [.. aaaa.Answers.OfType<AaaaRecord>().Select(r => r.Address.ToString()).Distinct()],
                    true);
            }
            catch (DnsResponseException)
            {
                // Timeout or unreachable: the next resolver.
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break; // budget spent
            }
        }
        return new DnsAnswer([], [], false);
    }

    private static bool Failed(IDnsQueryResponse response) =>
        response.HasError && response.Header.ResponseCode != DnsHeaderResponseCode.NotExistentDomain;
}

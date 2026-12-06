using System.Collections.Concurrent;
using TimeOps.Application.Abstractions;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>Public DNS for tests: hostname → answer; unknown hostnames answer with no records (never the network).</summary>
public sealed class FakeDnsResolver : IDnsResolver
{
    public ConcurrentDictionary<string, DnsAnswer> Answers { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<string> Queries { get; } = new();

    public Task<DnsAnswer> ResolveAsync(string hostname, IReadOnlyList<string> servers, TimeSpan budget, CancellationToken ct)
    {
        Queries.Enqueue(hostname);
        return Task.FromResult(Answers.GetValueOrDefault(hostname) ?? new DnsAnswer([], [], true));
    }
}

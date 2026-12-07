using System.Collections.Concurrent;
using TimeOps.Application.Abstractions;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>Public DNS for tests: hostname (or <c>*.parent</c>) → answer; unknown hostnames answer with no records (never the network).</summary>
public sealed class FakeDnsResolver : IDnsResolver
{
    public ConcurrentDictionary<string, DnsAnswer> Answers { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<string> Queries { get; } = new();

    public Task<DnsAnswer> ResolveAsync(string hostname, IReadOnlyList<string> servers, TimeSpan budget, CancellationToken ct)
    {
        Queries.Enqueue(hostname);
        if (Answers.TryGetValue(hostname, out var exact)) return Task.FromResult(exact);
        // A wildcard record ("*.apps.example.com") answers for any label directly under it.
        var dot = hostname.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && Answers.TryGetValue("*" + hostname[dot..], out var wildcard)) return Task.FromResult(wildcard);
        return Task.FromResult(new DnsAnswer([], [], true));
    }
}

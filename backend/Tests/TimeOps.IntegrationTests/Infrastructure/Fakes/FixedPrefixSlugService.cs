using TimeOps.Application.Services;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>Replaces the real slug service to prove (and show) how tests swap a port for a fake.</summary>
public sealed class FixedPrefixSlugService : IWorkspaceSlugService
{
    public const string Prefix = "stub-";

    public Task<string> GenerateUniqueAsync(string name, CancellationToken ct) =>
        Task.FromResult($"{Prefix}{Guid.NewGuid():N}"[..20]);
}

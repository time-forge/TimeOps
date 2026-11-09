using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>Server feature factory: SSH is the scripted <see cref="FakeSshConnector"/> (no network).</summary>
public sealed class ServerApiFactory : TimeOpsApiFactory
{
    public FakeSshConnector Ssh { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<ISshConnector>(Ssh));
}

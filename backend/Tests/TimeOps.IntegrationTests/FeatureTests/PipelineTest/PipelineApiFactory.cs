using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Features.Builds;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.FeatureTests.PipelineTest;

/// <summary>Builds and Docker applications together: <see cref="FakeBuildHosts"/> builds, <see cref="FakeDockerDaemon"/> applies over the scripted SSH.</summary>
public sealed class PipelineApiFactory : TimeOpsApiFactory
{
    public PipelineApiFactory()
    {
        var profiles = Ssh.ProfileRunner;
        Ssh.ProfileRunner = (host, script) => FakeDockerDaemon.IsDockerScript(script) ? Docker.Run(host, script) : profiles(host, script);
        var api = new FakeDockerApi(Docker);
        Ssh.StreamOpener = (host, _) => api.Open(host);
    }

    public FakeBuildHosts Hosts { get; } = new();

    public FakeSshConnector Ssh { get; } = new();

    public FakeDockerDaemon Docker { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IBuildHosts>(Hosts));
        services.Replace(ServiceDescriptor.Singleton<ISshConnector>(Ssh));
    }
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>Docker feature factory: SSH is the scripted <see cref="FakeSshConnector"/>, Docker scripts answered by <see cref="FakeDockerDaemon"/>.</summary>
public sealed class DockerApiFactory : TimeOpsApiFactory
{
    public DockerApiFactory()
    {
        var profiles = Ssh.ProfileRunner;
        Ssh.ProfileRunner = (host, script) => FakeDockerDaemon.IsDockerScript(script) ? Docker.Run(host, script) : profiles(host, script);
    }

    public FakeSshConnector Ssh { get; } = new();

    public FakeDockerDaemon Docker { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<ISshConnector>(Ssh));
}

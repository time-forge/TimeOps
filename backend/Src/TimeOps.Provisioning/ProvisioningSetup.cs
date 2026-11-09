using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning;

public static class ProvisioningSetup
{
    /// <summary>Engine services every host needs: the SSH connector (stateless, singleton).</summary>
    public static IServiceCollection AddTimeOpsProvisioning(this IServiceCollection services)
    {
        services.TryAddSingleton<ISshConnector, SshNetConnector>();
        return services;
    }
}

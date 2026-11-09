using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace TimeOps.Application;

/// <summary>Assembly marker (Scrutor scans) and Application DI registration.</summary>
public static class ApplicationSetup
{
    public static IServiceCollection AddTimeOpsApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ApplicationSetup).Assembly, includeInternalTypes: true);
        return services;
    }
}

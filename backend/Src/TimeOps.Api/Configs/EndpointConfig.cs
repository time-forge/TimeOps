using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Api.Endpoints;

namespace TimeOps.Api.Configs;

internal static class EndpointConfig
{
    public static IServiceCollection AddEndpoints(this IServiceCollection services)
    {
        var descriptors = typeof(EndpointConfig).Assembly.DefinedTypes
            .Where(type => type is { IsAbstract: false, IsInterface: false } && type.IsAssignableTo(typeof(IEndpoint)))
            .Select(type => ServiceDescriptor.Transient(typeof(IEndpoint), type))
            .ToArray();
        services.TryAddEnumerable(descriptors);
        return services;
    }

    public static WebApplication MapEndpoints(this WebApplication app, RouteGroupBuilder group)
    {
        foreach (var endpoint in app.Services.GetRequiredService<IEnumerable<IEndpoint>>())
            endpoint.Map(group);
        return app;
    }
}

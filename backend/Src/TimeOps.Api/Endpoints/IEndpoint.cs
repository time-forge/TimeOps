namespace TimeOps.Api.Endpoints;

/// <summary>A group of minimal API endpoints, discovered and mapped under /api/v1 (Configs/EndpointConfig).</summary>
public interface IEndpoint
{
    void Map(RouteGroupBuilder group);
}

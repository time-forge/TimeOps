using TimeOps.Contracts.Systems;

namespace TimeOps.Api.Endpoints;

/// <summary>Facts about the running TimeOps (its version), for every signed-in user. Keeps the default <c>no-store</c>.</summary>
public sealed class SystemEndpoints : IEndpoint
{
    public const string Group = "/system";
    public const string Tag = "System";

    public static class Operations
    {
        public const string GetSystemInfo = "GetSystemInfo";
    }

    public void Map(RouteGroupBuilder group) =>
        group.MapGroup(Group).WithTags(Tag)
            .MapGet(string.Empty, (HttpContext http) => ApiResults.Ok(http, SystemInfo.Current))
            .WithName(Operations.GetSystemInfo)
            .Produces<ApiResponse<SystemInfoResponse>>();
}

using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Servers;

namespace TimeOps.Api.Endpoints;

/// <summary>Settings the UI reads at start (e.g. how often to poll server metrics).</summary>
public sealed class SettingsEndpoints : IEndpoint
{
    public const string Group = "/settings";
    public const string Tag = "Settings";
    public const string Ui = "/ui";

    public static class Operations
    {
        public const string GetUi = "GetUiSettings";
    }

    public void Map(RouteGroupBuilder group) =>
        group.MapGroup(Group).WithTags(Tag)
            .MapGet(Ui, (HttpContext http, ISettingsService service) => ApiResults.Ok(http, service.GetUiSettings()))
            .WithName(Operations.GetUi)
            .Produces<ApiResponse<UiSettingsResponse>>();
}

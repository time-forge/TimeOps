namespace TimeOps.Api;

public static class ApiRoutes
{
    /// <summary>Every endpoint is mapped under this prefix (frontend: axios baseURL "/api" + "/v1/...").</summary>
    public const string Prefix = "/api/v1";

    /// <summary>Everything under it is the API (any version); the UI never answers there (Extensions/WebUi.cs).</summary>
    public const string ApiPrefix = "/api";

    /// <summary>SignalR hubs (<c>/hubs/runs</c>, <c>/hubs/terminal</c>).</summary>
    public const string HubsPrefix = "/hubs";

    public const string OpenApiPrefix = "/openapi";

    /// <summary>OpenAPI document used by `pnpm gen:api` (Development only).</summary>
    public const string OpenApiDocument = OpenApiPrefix + "/{documentName}.json";
}

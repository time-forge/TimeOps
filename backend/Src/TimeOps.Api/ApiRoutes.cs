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

    /// <summary>Liveness probe: the process answers (no dependency checked). Anonymous.</summary>
    public const string Liveness = "/healthz";

    /// <summary>Readiness / startup probe: the database answers. Anonymous; 503 when not ready.</summary>
    public const string Readiness = "/readyz";

    /// <summary>OpenAPI document used by `pnpm gen:api` (Development only).</summary>
    public const string OpenApiDocument = OpenApiPrefix + "/{documentName}.json";
}

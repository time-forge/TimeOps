namespace TimeOps.Api;

public static class ApiRoutes
{
    /// <summary>Every endpoint is mapped under this prefix (frontend: axios baseURL "/api" + "/v1/...").</summary>
    public const string Prefix = "/api/v1";

    /// <summary>OpenAPI document used by `pnpm gen:api` (Development only).</summary>
    public const string OpenApiDocument = "/openapi/{documentName}.json";
}

using TimeOps.Api;
using TimeOps.Api.Endpoints;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

internal static class AuthRoutes
{
    public const string Setup = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Setup;
    public const string Login = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Login;
    public const string Logout = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Logout;
    public const string Me = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Me;
    public const string Password = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Password;
}

using TimeOps.Api;
using TimeOps.Api.Endpoints;

namespace TimeOps.IntegrationTests.FeatureTests.AuthTest;

internal static class AuthRoutes
{
    public const string Setup = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Setup;
    public const string Login = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Login;
    public const string Logout = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Logout;
    public const string Me = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Me;
    public const string TwoFactor = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.TwoFactor;
    public const string TwoFactorSetup = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.TwoFactorSetup;
    public const string TwoFactorEnable = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.TwoFactorEnable;
    public const string TwoFactorRecoveryCodes = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.TwoFactorRecoveryCodes;
    public const string TwoFactorDisable = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.TwoFactorDisable;
    public const string Password = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Password;
}

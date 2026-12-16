using TimeOps.Application.Common;

namespace TimeOps.Application.Features.RolePermissions;

public static class RoleErrors
{
    public static class Codes
    {
        public const string PermissionsChanged = "ROLE_PERMISSIONS_CHANGED";
    }

    public static AppError PermissionsChanged =>
        AppError.Conflict(Codes.PermissionsChanged, "Someone else changed these permissions at the same moment. Reload and try again.");
}

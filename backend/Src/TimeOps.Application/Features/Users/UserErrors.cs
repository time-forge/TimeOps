using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Users;

public static class UserErrors
{
    public static class Codes
    {
        public const string NotFound = "USER_NOT_FOUND";
        public const string OwnRoles = "USER_OWN_ROLES";
    }

    public static AppError NotFound(Guid userId) => AppError.NotFound(Codes.NotFound, $"User '{userId}' was not found.");

    /// <summary>Also keeps at least one system admin: the one making the change.</summary>
    public static AppError OwnRoles =>
        AppError.Conflict(Codes.OwnRoles, "You cannot change your own roles. Ask another system admin.");
}

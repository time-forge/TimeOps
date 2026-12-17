using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Users;

public static class UserErrors
{
    public static class Codes
    {
        public const string NotFound = "USER_NOT_FOUND";
        public const string OwnRoles = "USER_OWN_ROLES";
        public const string OwnAccount = "USER_OWN_ACCOUNT";
        public const string OwnTwoFactor = "USER_OWN_TWO_FACTOR";
    }

    public static AppError NotFound(Guid userId) => AppError.NotFound(Codes.NotFound, $"User '{userId}' was not found.");

    /// <summary>Also keeps at least one system admin: the one making the change.</summary>
    public static AppError OwnRoles =>
        AppError.Conflict(Codes.OwnRoles, "You cannot change your own roles. Ask another system admin.");

    /// <summary>Locking or deleting oneself; like <see cref="OwnRoles"/>, it keeps at least one system admin.</summary>
    public static AppError OwnAccount =>
        AppError.Conflict(Codes.OwnAccount, "You cannot lock or delete your own account. Ask another system admin.");

    /// <summary>The account page asks for the password and a code; a reset by oneself would be a way around both.</summary>
    public static AppError OwnTwoFactor =>
        AppError.Conflict(Codes.OwnTwoFactor, "You cannot reset your own two-factor authentication here. Turn it off on your account page.");
}

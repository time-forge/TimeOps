using FluentValidation.Results;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Auth;

public static class AuthErrors
{
    public static class Codes
    {
        public const string InvalidCredentials = "AUTH_INVALID_CREDENTIALS";
        public const string WrongPassword = "AUTH_WRONG_PASSWORD";
        public const string LockedOut = "AUTH_LOCKED_OUT";
        public const string AccountLocked = "AUTH_ACCOUNT_LOCKED";
        public const string SetupCompleted = "AUTH_SETUP_COMPLETED";
        public const string SessionExpired = "AUTH_SESSION_EXPIRED";
        public const string TwoFactorRequired = "AUTH_TWO_FACTOR_REQUIRED";
        public const string TwoFactorInvalid = "AUTH_TWO_FACTOR_INVALID";
        public const string WrongCode = "AUTH_WRONG_CODE";
        public const string TwoFactorSetupExpired = "AUTH_TWO_FACTOR_SETUP_EXPIRED";
        public const string TwoFactorOff = "AUTH_TWO_FACTOR_OFF";
        public const string TwoFactorMandatory = "AUTH_TWO_FACTOR_MANDATORY";
        public const string TwoFactorSetupRequired = "AUTH_TWO_FACTOR_SETUP_REQUIRED";
        public const string TwoFactorOwnFirst = "AUTH_TWO_FACTOR_OWN_FIRST";
        public const string UserNotFound = "AUTH_USER_NOT_FOUND";
    }

    private const int Unauthorized = 401;

    /// <summary>Same answer for an unknown email and a wrong password (no account enumeration).</summary>
    public static AppError InvalidCredentials =>
        AppError.WithStatus(Unauthorized, Codes.InvalidCredentials, "The email or password is incorrect.");

    /// <summary>The current password does not match. 400, not 401: the session itself is fine.</summary>
    public static AppError WrongPassword =>
        AppError.BadRequest(Codes.WrongPassword, "The current password is incorrect.");

    public static AppError LockedOut =>
        AppError.Forbidden(Codes.LockedOut, "Too many failed sign-in attempts. Try again in a few minutes.");

    /// <summary>Locked by a system admin. Only after the right password, so nobody can probe for locked accounts.</summary>
    public static AppError AccountLocked =>
        AppError.Forbidden(Codes.AccountLocked, "This account is locked. Ask a system admin to unlock it.");

    public static AppError SetupCompleted =>
        AppError.Conflict(Codes.SetupCompleted, "Setup is already completed. Sign in instead.");

    /// <summary>Sign-in: the password is right, a code is needed. Only after the right password.</summary>
    public static AppError TwoFactorRequired =>
        AppError.WithStatus(Unauthorized, Codes.TwoFactorRequired, "Enter the code of your authenticator app.");

    public static AppError TwoFactorInvalid =>
        AppError.WithStatus(Unauthorized, Codes.TwoFactorInvalid, "The code is wrong or was already used.");

    /// <summary>A missing or wrong code of a signed-in user. 400 like <see cref="WrongPassword"/>: the session is fine.</summary>
    public static AppError WrongCode =>
        AppError.BadRequest(Codes.WrongCode, "The code is wrong or was already used. Wait for the next code of your app.");

    public static AppError TwoFactorSetupExpired =>
        AppError.Conflict(Codes.TwoFactorSetupExpired, "This setup has expired. Start again with a new QR code.");

    public static AppError TwoFactorOff =>
        AppError.Conflict(Codes.TwoFactorOff, "Two-factor authentication is off.");

    /// <summary>Turning it off while it is required for the user.</summary>
    public static AppError TwoFactorMandatory =>
        AppError.Conflict(Codes.TwoFactorMandatory, "Two-factor authentication is required for your account, so you cannot turn it off.");

    /// <summary>It is required for the signed-in user and not on: nothing else is open to them.</summary>
    public static AppError TwoFactorSetupRequired =>
        AppError.Forbidden(Codes.TwoFactorSetupRequired, "Two-factor authentication is required for your account. Set it up first.");

    /// <summary>Whoever requires it of others has it on, so they know that it works here.</summary>
    public static AppError TwoFactorOwnFirst =>
        AppError.Conflict(Codes.TwoFactorOwnFirst, "Turn on two-factor authentication for your own account first.");

    /// <summary>The cookie is valid but its user no longer exists.</summary>
    public static AppError SessionExpired =>
        AppError.WithStatus(Unauthorized, Codes.SessionExpired, "Your session has expired. Sign in again.");

    /// <summary>
    /// No user has this email. Only the host's <c>reset-password</c> command returns it (whoever runs it can read the
    /// database anyway); sign-in answers <see cref="InvalidCredentials"/> instead.
    /// </summary>
    public static AppError UserNotFound(string email) =>
        AppError.NotFound(Codes.UserNotFound, $"No user has the email '{email}'.");

    /// <summary>Identity error codes about the user name/email; every other rejection is about the password.</summary>
    private static readonly HashSet<string> EmailErrorCodes =
        [nameof(IdentityErrorDescriber.InvalidUserName), nameof(IdentityErrorDescriber.InvalidEmail),
         nameof(IdentityErrorDescriber.DuplicateUserName), nameof(IdentityErrorDescriber.DuplicateEmail)];

    /// <summary>
    /// Identity's rejection of a new user as a validation error: user name/email problems on <c>email</c>, the password
    /// rules (digit, upper case, symbol, ...) on <paramref name="passwordField"/>.
    /// </summary>
    public static AppError Rejected(
        IEnumerable<IdentityError> errors, string passwordField = nameof(Contracts.Auth.SetupRequest.Password)) =>
        AppError.Validation(new ValidationResult(errors.Select(e => new ValidationFailure(
            EmailErrorCodes.Contains(e.Code)
                ? nameof(Contracts.Auth.SetupRequest.Email)
                : passwordField,
            e.Description))));
}

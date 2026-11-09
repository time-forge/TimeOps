using FluentValidation.Results;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Auth;

public static class AuthErrors
{
    public static class Codes
    {
        public const string InvalidCredentials = "AUTH_INVALID_CREDENTIALS";
        public const string LockedOut = "AUTH_LOCKED_OUT";
        public const string SetupCompleted = "AUTH_SETUP_COMPLETED";
        public const string SessionExpired = "AUTH_SESSION_EXPIRED";
    }

    private const int Unauthorized = 401;

    /// <summary>Same answer for an unknown email and a wrong password (no account enumeration).</summary>
    public static AppError InvalidCredentials =>
        AppError.WithStatus(Unauthorized, Codes.InvalidCredentials, "The email or password is incorrect.");

    public static AppError LockedOut =>
        AppError.Forbidden(Codes.LockedOut, "Too many failed sign-in attempts. Try again in a few minutes.");

    public static AppError SetupCompleted =>
        AppError.Conflict(Codes.SetupCompleted, "Setup is already completed. Sign in instead.");

    /// <summary>The cookie is valid but its user no longer exists.</summary>
    public static AppError SessionExpired =>
        AppError.WithStatus(Unauthorized, Codes.SessionExpired, "Your session has expired. Sign in again.");

    /// <summary>Identity's password rules (digit, upper case, symbol, ...) as a validation error on <c>password</c>.</summary>
    public static AppError PasswordRejected(IEnumerable<IdentityError> errors) =>
        AppError.Validation(new ValidationResult(
            errors.Select(e => new ValidationFailure(nameof(Contracts.Auth.SetupRequest.Password), e.Description))));
}

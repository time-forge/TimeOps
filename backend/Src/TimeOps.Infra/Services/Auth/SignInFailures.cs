using Microsoft.AspNetCore.Identity;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Services.Auth;

internal static class SignInFailures
{
    /// <summary>
    /// A wrong password or code counts towards lockout; the next attempt (even a right one) reports the lock. A user locked
    /// or deleted by a system admin since it was read needs no count.
    /// </summary>
    public static async Task CountFailureAsync(this UserManager<User> users, User user)
    {
        var counted = await users.AccessFailedAsync(user);
        if (!counted.Succeeded && counted.Errors.Any(e => e.Code != nameof(IdentityErrorDescriber.ConcurrencyFailure)))
            throw new InvalidOperationException(
                $"Recording a failed sign-in failed: {string.Join("; ", counted.Errors.Select(e => e.Code))}");
    }
}

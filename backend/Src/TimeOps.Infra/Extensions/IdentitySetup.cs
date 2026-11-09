using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Services.Auth;

namespace TimeOps.Infra.Extensions;

/// <summary>
/// Identity core (users, roles, password hashing, lockout) over <see cref="AppDbContext"/>. No ASP.NET: hosts add
/// sign-in/cookies themselves (the Api calls <c>AddSignInManager()</c> on the returned builder).
/// </summary>
public static class IdentitySetup
{
    public const int PasswordMinLength = Application.Features.Auth.Validators.AuthValidation.PasswordMinLength;
    public const int MaxFailedAccessAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>Empty = Identity skips the character check.</summary>
    private const string AnyUserNameCharacter = "";

    public static IdentityBuilder AddTimeOpsIdentity(this IServiceCollection services)
    {
        services.AddSingleton<SetupLock>();
        services.AddSingleton<LoginLock>();
        return services
            .AddIdentityCore<User>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // The user name is the email: allow every character a valid email may contain (o'brien@, müller@).
                options.User.AllowedUserNameCharacters = AnyUserNameCharacter;
                options.Password.RequiredLength = PasswordMinLength;
                options.Lockout.MaxFailedAccessAttempts = MaxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<AppDbContext>();
    }
}

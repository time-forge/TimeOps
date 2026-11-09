using System.Security.Claims;
using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Auth;

/// <summary>
/// A successful sign-in: the principal the host turns into a cookie (the Api calls <c>HttpContext.SignInAsync</c>),
/// whether the cookie outlives the browser session, and the user to return.
/// </summary>
public sealed record SignInGrant(ClaimsPrincipal Principal, bool IsPersistent, CurrentUserResponse User);

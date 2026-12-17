using TimeOps.Contracts.Auth;

namespace TimeOps.Application.Features.Settings;

/// <summary>Section <c>two_factor</c> (installation): who must use two-factor authentication (default nobody).</summary>
public sealed record TwoFactorSettings(TwoFactorRequirement RequiredFor);

using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Domains.Share;

namespace TimeOps.Infra.Services.Auth;

public sealed class TwoFactorRequirementService(
    ISettingValueService values,
    IUserRepository users,
    ITerminalService terminals,
    ICurrentActor actor,
    IValidator<UpdateTwoFactorRequirementRequest> validator) : ITwoFactorRequirementService
{
    public async Task<Result<TwoFactorRequirementResponse>> GetAsync(CancellationToken ct) =>
        ToResponse(await values.GetAsync(SettingSections.TwoFactor, null, ct));

    public async Task<Result<TwoFactorRequirementResponse>> UpdateAsync(UpdateTwoFactorRequirementRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (request.RequiredFor != TwoFactorRequirement.Nobody
            && !(actor.UserId is { } userId && await users.HasTwoFactorAsync(userId, ct))) return AuthErrors.TwoFactorOwnFirst;

        var saved = await values.SaveAsync(SettingSections.TwoFactor, null, new TwoFactorSettings(request.RequiredFor), request.ChangeToken,
            actor.Name ?? AggregateRoot.SystemActor, ct);
        if (saved.IsFailed) return saved.ToResult();
        await CloseTerminalsAsync(request.RequiredFor);
        return ToResponse(saved.Value);
    }

    public async Task<bool> IsRequiredAsync(Guid userId, CancellationToken ct) =>
        (await values.GetAsync(SettingSections.TwoFactor, null, ct)).Value.RequiredFor switch
        {
            TwoFactorRequirement.Nobody => false,
            TwoFactorRequirement.SystemAdmins => await users.HasRoleAsync(userId, Roles.SystemAdmin, ct),
            _ => true,
        };

    public async Task<bool> IsSetupMissingAsync(Guid userId, CancellationToken ct) =>
        await IsRequiredAsync(userId, ct) && !await users.HasTwoFactorAsync(userId, ct);

    /// <summary>The requirement is checked when a terminal opens: an open one must not outlive it. Saved already: not cancelled.</summary>
    private async Task CloseTerminalsAsync(TwoFactorRequirement requiredFor)
    {
        if (requiredFor == TwoFactorRequirement.Nobody) return;
        var systemAdmins = await users.ListIdsWithRoleAsync(Roles.SystemAdmin, CancellationToken.None);
        foreach (var user in await users.ListAsync(CancellationToken.None))
            if (!user.TwoFactorEnabled && (requiredFor == TwoFactorRequirement.Everyone || systemAdmins.Contains(user.Id)))
                await terminals.CloseAllForUserAsync(user.Id);
    }

    private static TwoFactorRequirementResponse ToResponse(StoredSetting<TwoFactorSettings> stored) =>
        new(stored.Value.RequiredFor, stored.ChangeToken);
}

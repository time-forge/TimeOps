using FluentResults;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Users;
using TimeOps.Application.Services;
using TimeOps.Contracts.Auth;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Security.TwoFactor;

namespace TimeOps.Infra.Services.Auth;

/// <summary>Two-factor use cases. Never logs a key, a code or a recovery code.</summary>
public sealed class TwoFactorService(
    UserManager<User> users,
    ITwoFactorRepository twoFactors,
    ITwoFactorRequirementService requirement,
    IUserClaimsPrincipalFactory<User> principals,
    ISecretProtector secrets,
    IValidator<ConfirmTwoFactorRequest> confirmValidator,
    IValidator<EnableTwoFactorRequest> enableValidator,
    LoginLock loginLock,
    TimeProvider time,
    ICurrentActor actor,
    IAuditService audit) : ITwoFactorService
{
    /// <summary>The name authenticator apps show.</summary>
    private const string Issuer = "TimeOps";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<TwoFactorStatusResponse>> GetStatusAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        var required = await requirement.IsRequiredAsync(userId, ct);
        if (!user.TwoFactorEnabled) return new TwoFactorStatusResponse(false, null, 0, required);

        var twoFactor = await twoFactors.FindAsync(userId, ct);
        return new TwoFactorStatusResponse(
            true, twoFactor?.EnabledAt, await twoFactors.CountUnusedRecoveryCodesAsync(userId, ct), required);
    }

    public async Task<Result<TwoFactorSetupResponse>> BeginSetupAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken ct)
    {
        var validation = await confirmValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        using var _ = await loginLock.AcquireAsync(ct);
        var confirmed = await ConfirmAsync(userId, request, ct);
        if (confirmed.IsFailed) return confirmed.ToResult();
        var user = confirmed.Value;

        var twoFactor = await twoFactors.FindAsync(userId, ct);
        if (twoFactor is null)
        {
            twoFactor = new UserTwoFactor(userId);
            await twoFactors.AddAsync(twoFactor, ct);
        }
        var key = Totp.CreateKey();
        twoFactor.BeginSetup(secrets.Encrypt(key, KeyScope(userId)), Now);
        await twoFactors.SaveChangesAsync(ct);
        return new TwoFactorSetupResponse(key, Totp.CreateUri(Issuer, user.Email!, key));
    }

    public async Task<Result<TwoFactorEnabled>> EnableAsync(
        Guid userId, EnableTwoFactorRequest request, bool isPersistent, CancellationToken ct)
    {
        var validation = await enableValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        using var _ = await loginLock.AcquireAsync(ct);
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        if (await users.IsLockedOutAsync(user)) return AuthErrors.LockedOut;

        var now = Now;
        var twoFactor = await twoFactors.FindAsync(userId, ct);
        if (twoFactor is null || !twoFactor.HasPendingSetup(now)) return AuthErrors.TwoFactorSetupExpired;

        var key = secrets.Decrypt(twoFactor.PendingKeyCiphertext!, KeyScope(userId));
        if (Totp.Match(key, request.Code, now, lastUsedStep: null) is not { } step)
        {
            await users.CountFailureAsync(user);
            return AuthErrors.WrongCode;
        }

        twoFactor.ConfirmSetup(step, now);
        var codes = RecoveryCodes.Create();
        await twoFactors.ReplaceRecoveryCodesAsync(userId, HashAll(codes), ct);
        user.SetTwoFactor(true);
        await SaveAsync(user);
        await audit.RecordAsync(AuthAudit.TwoFactorEnabled(user), ct);
        return new TwoFactorEnabled(await GrantAsync(user, isPersistent), new RecoveryCodesResponse(codes));
    }

    public async Task<Result<RecoveryCodesResponse>> ReplaceRecoveryCodesAsync(
        Guid userId, ConfirmTwoFactorRequest request, CancellationToken ct)
    {
        var validation = await confirmValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        using var _ = await loginLock.AcquireAsync(ct);
        var confirmed = await ConfirmAsync(userId, request, ct);
        if (confirmed.IsFailed) return confirmed.ToResult();
        if (!confirmed.Value.TwoFactorEnabled) return AuthErrors.TwoFactorOff;

        var codes = RecoveryCodes.Create();
        await twoFactors.ReplaceRecoveryCodesAsync(userId, HashAll(codes), ct);
        await twoFactors.SaveChangesAsync(ct);
        await audit.RecordAsync(AuthAudit.RecoveryCodesCreated(confirmed.Value), ct);
        return new RecoveryCodesResponse(codes);
    }

    public async Task<Result<SignInGrant>> DisableAsync(
        Guid userId, ConfirmTwoFactorRequest request, bool isPersistent, CancellationToken ct)
    {
        var validation = await confirmValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        // Before the code is checked: a refusal must not use it up.
        if (await requirement.IsRequiredAsync(userId, ct)) return AuthErrors.TwoFactorMandatory;

        using var _ = await loginLock.AcquireAsync(ct);
        var confirmed = await ConfirmAsync(userId, request, ct);
        if (confirmed.IsFailed) return confirmed.ToResult();
        var user = confirmed.Value;
        if (!user.TwoFactorEnabled) return AuthErrors.TwoFactorOff;

        await twoFactors.RemoveAsync(userId, ct);
        user.SetTwoFactor(false);
        await SaveAsync(user);
        await audit.RecordAsync(AuthAudit.TwoFactorDisabled(user), ct);
        return await GrantAsync(user, isPersistent);
    }

    public async Task<Result> ResetAsync(Guid userId, CancellationToken ct)
    {
        if (userId == actor.UserId) return UserErrors.OwnTwoFactor;

        using var _ = await loginLock.AcquireAsync(ct);
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return UserErrors.NotFound(userId);
        if (!user.TwoFactorEnabled) return Result.Ok();

        await twoFactors.RemoveAsync(userId, ct);
        user.SetTwoFactor(false);
        await SaveAsync(user);
        await audit.RecordAsync(AuthAudit.TwoFactorReset(user), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<SecondFactorResult> CheckAsync(User user, string? code, string? recoveryCode, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            var twoFactor = await twoFactors.FindAsync(user.Id, ct);
            // On without a key cannot happen through TimeOps; if it does, nobody gets in without a recovery code.
            if (twoFactor?.KeyCiphertext is not { } ciphertext) return SecondFactorResult.Wrong;
            var step = Totp.Match(secrets.Decrypt(ciphertext, KeyScope(user.Id)), code, Now, twoFactor.LastUsedStep);
            return step is { } matched && await twoFactors.TryUseStepAsync(user.Id, matched, ct)
                ? SecondFactorResult.Accepted
                : SecondFactorResult.Wrong;
        }
        if (string.IsNullOrWhiteSpace(recoveryCode)) return SecondFactorResult.Missing;
        if (!await twoFactors.TryUseRecoveryCodeAsync(user.Id, RecoveryCodes.Hash(recoveryCode), Now, ct)) return SecondFactorResult.Wrong;
        await audit.RecordAsync(AuthAudit.RecoveryCodeUsed(user), ct);
        return SecondFactorResult.Accepted;
    }

    /// <summary>The password, and a code when two-factor is on; the caller validated the request. Only both together clear earlier failures.</summary>
    private async Task<Result<User>> ConfirmAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AuthErrors.SessionExpired;
        if (await users.IsLockedOutAsync(user)) return AuthErrors.LockedOut;
        if (!await users.CheckPasswordAsync(user, request.CurrentPassword))
        {
            await users.CountFailureAsync(user);
            return AuthErrors.WrongPassword;
        }
        if (user.TwoFactorEnabled)
        {
            var second = await CheckAsync(user, request.Code, request.RecoveryCode, ct);
            if (second == SecondFactorResult.Wrong) await users.CountFailureAsync(user);
            if (second != SecondFactorResult.Accepted) return AuthErrors.WrongCode;
        }
        await users.ResetAccessFailedCountAsync(user);
        return user;
    }

    /// <summary>Identity saves the user on the shared context, so the key and the codes are written with it or not at all.</summary>
    private async Task SaveAsync(User user)
    {
        var saved = await users.UpdateAsync(user);
        if (!saved.Succeeded)
            throw new InvalidOperationException($"Saving two-factor failed: {string.Join("; ", saved.Errors.Select(e => e.Code))}");
    }

    /// <summary>Two-factor was just turned on, or off because it is not required: no setup is missing.</summary>
    private async Task<SignInGrant> GrantAsync(User user, bool isPersistent) =>
        new(await principals.CreateAsync(user), isPersistent,
            user.ToResponse(await users.GetRolesAsync(user), twoFactorSetupRequired: false));

    private static List<string> HashAll(IEnumerable<string> codes) => codes.Select(RecoveryCodes.Hash).ToList();

    /// <summary>Bound to the user: users belong to no workspace, and a key copied to another user does not decrypt.</summary>
    private static SecretScope KeyScope(Guid userId) => new(userId, SecretPurposes.TwoFactorKey);
}

using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.ApiTokens;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Domains.Share;

namespace TimeOps.Infra.Services.ApiTokens;

public sealed class ApiTokenService(
    IApiTokenRepository tokens,
    IWorkspaceRepository workspaces,
    IUserRepository users,
    IWorkspaceAccessService access,
    ICurrentActor actor,
    IAuditService audit,
    TimeProvider time,
    IValidator<CreateApiTokenRequest> validator) : IApiTokenService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<ApiTokenResponse>>> ListMineAsync(Guid userId, CancellationToken ct)
    {
        var names = await WorkspaceNamesAsync(ct);
        var now = Now;
        return (await tokens.ListForUserAsync(userId, ct)).Select(t => t.ToResponse(names, now)).ToList();
    }

    public async Task<Result<CreatedApiTokenResponse>> CreateAsync(Guid userId, CreateApiTokenRequest request, CancellationToken ct)
    {
        // JSON clients may leave out the list for an "all workspaces" token: read that as empty.
        request = request with { WorkspaceIds = request.WorkspaceIds ?? [] };
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var now = Now;
        if (await tokens.CountActiveForUserAsync(userId, now, ct) >= ApiToken.MaxActivePerUser) return ApiTokenErrors.LimitReached;
        var name = request.Name.Trim();
        if (await tokens.NameExistsAsync(userId, name, now, ct)) return ApiTokenErrors.NameTaken(name);
        var names = await WorkspaceNamesAsync(ct);
        // One the user may not use answers like one that does not exist. A role lost later counts on every call (MCP).
        var roles = await access.ListRolesAsync(request.WorkspaceIds, ct);
        foreach (var workspaceId in request.WorkspaceIds)
            if (!names.ContainsKey(workspaceId) || !roles.ContainsKey(workspaceId)) return ApiTokenErrors.WorkspaceNotFound(workspaceId);

        var value = ApiTokenValues.Generate();
        var token = new ApiToken(userId, name, ApiTokenValues.Hash(value), value[..ApiToken.DisplayPrefixLength], request.Scopes.Distinct().ToList(),
            request.AllWorkspaces, request.WorkspaceIds, now.AddDays(request.ExpiresInDays), actor.Name ?? AggregateRoot.SystemActor, now);
        await tokens.AddAsync(token, ct);
        await tokens.SaveChangesAsync(ct);
        await audit.RecordAsync(ApiTokenAudit.Created(token), ct);
        return new CreatedApiTokenResponse(token.ToResponse(names, now), value);
    }

    public async Task<Result> RevokeMineAsync(Guid userId, Guid tokenId, CancellationToken ct) =>
        await RevokeAsync(await tokens.FindForUserAsync(userId, tokenId, ct), tokenId, ct);

    public async Task<Result<IReadOnlyList<ApiTokenResponse>>> ListAllAsync(CancellationToken ct)
    {
        var names = await WorkspaceNamesAsync(ct);
        var all = await tokens.ListAllAsync(ct);
        var owners = await users.ListEmailsAsync(all.Select(t => t.UserId).Distinct().ToList(), ct);
        var now = Now;
        return all.Select(t => t.ToResponse(names, now, owners.GetValueOrDefault(t.UserId))).ToList();
    }

    public async Task<Result> RevokeAsync(Guid tokenId, CancellationToken ct) =>
        await RevokeAsync(await tokens.FindAsync(tokenId, ct), tokenId, ct);

    private async Task<Result> RevokeAsync(ApiToken? token, Guid tokenId, CancellationToken ct)
    {
        if (token is null) return ApiTokenErrors.NotFound(tokenId);
        if (token.RevokedAt is not null) return Result.Ok();
        token.Revoke(Now);
        await tokens.SaveChangesAsync(ct);
        await audit.RecordAsync(ApiTokenAudit.Revoked(token), ct);
        return Result.Ok();
    }

    private async Task<IReadOnlyDictionary<Guid, string>> WorkspaceNamesAsync(CancellationToken ct) =>
        (await workspaces.ListAsync(ct)).ToDictionary(w => w.Id, w => w.Name);
}

using FluentResults;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Application.Services;
using TimeOps.Contracts.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Security;
using TimeOps.Security.Network;
using TimeOps.Security.Rules;

namespace TimeOps.Infra.Services.SecurityRules;

public sealed class SecurityRuleService(
    ISecurityRuleRepository rules,
    Snapshot<RuleSet> applied,
    IOptions<SecurityOptions> options,
    IAuditService audit,
    ICurrentActor actor,
    TimeProvider time,
    IValidator<CreateSecurityRuleRequest> createValidator,
    IValidator<UpdateSecurityRuleRequest> updateValidator,
    ILogger<SecurityRuleService> logger) : ISecurityRuleService
{
    /// <summary>Field names in the audit details: the request's.</summary>
    private static class Fields
    {
        public const string Name = "name";
        public const string Action = "action";
        public const string Enabled = "enabled";
        public const string Conditions = "conditions";
        public const string RateLimit = "rateLimit";
    }

    private string? OwnAddress => actor.ClientIp is { } ip ? ClientAddress.Normalize(ip).ToString() : null;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<SecurityRuleListResponse>> ListAsync(CancellationToken ct) =>
        new SecurityRuleListResponse(options.Value.RulesEnabled, OwnAddress, [.. (await rules.ListAsync(ct)).Select(rule => rule.ToResponse())]);

    public async Task<Result<SecurityRuleResponse>> CreateAsync(CreateSecurityRuleRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var all = await rules.ListAsync(ct);
        var definition = request.ToDefinition(request.Kind.ToRule());
        var kind = definition.Kind.ToEntity();
        if (all.Count(r => !r.IsSystem && r.Kind == kind) >= SecurityRule.MaxUserRules) return SecurityRuleErrors.LimitReached;
        if (request.Enabled && OwnAccess.IsBlockedBy(definition, actor.ClientIp, Guid.Empty)) return SecurityRuleErrors.BlocksYou(OwnAddress);

        var last = all.Select(r => r.Position).DefaultIfEmpty(SecurityRule.SystemPosition).Max();
        var rule = new SecurityRule(definition.Name, kind, definition.Action.ToEntity(), request.Enabled, last + 1,
            SecurityRuleMappings.Serialize(definition.Conditions), request.RateLimit?.PermitLimit, request.RateLimit?.WindowSeconds,
            actor.Name, Now);
        await rules.AddAsync(rule, ct);
        if (!await rules.TrySaveAsync(rule, ct)) return SecurityRuleErrors.NameTaken(rule.Name);

        await ApplyAsync();
        await audit.RecordAsync(SecurityRuleAudit.Created(rule), CancellationToken.None);
        return rule.ToResponse();
    }

    public async Task<Result<SecurityRuleResponse>> UpdateAsync(Guid ruleId, UpdateSecurityRuleRequest request, CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var rule = await rules.FindAsync(ruleId, ct);
        if (rule is null) return SecurityRuleErrors.NotFound(ruleId);
        if (request.ChangeToken is { } token && token != rule.ChangeToken) return CommonErrors.ConcurrencyConflict;

        var before = rule.ToDefinition();
        if (request.UpdatedKind() != before.Kind) return SecurityRuleErrors.KindFixed;
        var after = request.ToDefinition(before.Kind);
        var conditions = SecurityRuleMappings.Serialize(after.Conditions);
        var newConditions = conditions != SecurityRuleMappings.Serialize(before.Conditions);
        if (rule.IsSystem && newConditions) return SecurityRuleErrors.SystemConditionsFixed(rule.Name);

        var changed = new List<string>();
        if (after.Name != before.Name) changed.Add(Fields.Name);
        if (after.Action != before.Action) changed.Add(Fields.Action);
        if (request.Enabled != rule.Enabled) changed.Add(Fields.Enabled);
        if (newConditions) changed.Add(Fields.Conditions);
        if (after.RateLimit != before.RateLimit) changed.Add(Fields.RateLimit);
        if (changed.Count == 0) return rule.ToResponse();
        if (request.Enabled && OwnAccess.IsBlockedBy(after, actor.ClientIp, ruleId)) return SecurityRuleErrors.BlocksYou(OwnAddress);

        rule.Update(after.Name, after.Action.ToEntity(), request.Enabled, newConditions ? conditions : null,
            request.RateLimit?.PermitLimit, request.RateLimit?.WindowSeconds, actor.Name, Now);
        // The concurrency token also refuses a save racing this one (409 from the exception handler).
        if (!await rules.TrySaveAsync(rule, ct)) return SecurityRuleErrors.NameTaken(after.Name);

        await ApplyAsync();
        await audit.RecordAsync(SecurityRuleAudit.Updated(rule, changed), CancellationToken.None);
        return rule.ToResponse();
    }

    public async Task<Result> DeleteAsync(Guid ruleId, CancellationToken ct)
    {
        var rule = await rules.FindAsync(ruleId, ct);
        if (rule is null) return SecurityRuleErrors.NotFound(ruleId);
        if (rule.IsSystem) return SecurityRuleErrors.SystemNotDeletable(rule.Name);

        rules.Delete(rule);
        await rules.SaveChangesAsync(ct);

        await ApplyAsync();
        await audit.RecordAsync(SecurityRuleAudit.Deleted(rule), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<Result<IReadOnlyList<string>>> DisableAllAsync(CancellationToken ct)
    {
        var enabled = await rules.ListEnabledUserRulesAsync(ct);
        foreach (var rule in enabled) rule.Disable(actor.Name, Now);
        await rules.SaveChangesAsync(ct);

        await ApplyAsync();
        foreach (var rule in enabled) await audit.RecordAsync(SecurityRuleAudit.Updated(rule, [Fields.Enabled]), CancellationToken.None);
        return Result.Ok<IReadOnlyList<string>>([.. enabled.Select(rule => rule.Name)]);
    }

    /// <summary>
    /// The change is saved, so it counts in this process at once. A failed reload must not turn the save into an error: the
    /// library reads the rules again within its refresh interval.
    /// </summary>
    private async Task ApplyAsync()
    {
        try
        {
            await applied.ReloadAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            logger.LogError(error, "A security rule was saved but not applied yet; the next refresh applies it.");
        }
    }
}

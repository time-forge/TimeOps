using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentResults;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Settings;

/// <summary>Database-backed settings sections (spec 2026-12-08-settings-table-design): JSON per section, saved over the defaults.</summary>
public sealed class SettingValueService(
    ISettingRepository settings,
    IAuditService audit,
    TimeProvider time,
    ILogger<SettingValueService> logger) : ISettingValueService
{
    /// <summary>camelCase fields, enums as snake-case strings (the same as the Api's JSON).</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<StoredSetting<T>> GetAsync<T>(SettingSection<T> section, Guid? workspaceId, CancellationToken ct) where T : class
    {
        CheckScope(section, workspaceId);
        var row = await settings.FindAsync(workspaceId, section.Key, ct);
        return row is null ? new StoredSetting<T>(section.Defaults, null) : new StoredSetting<T>(Read(section, row), row.ChangeToken);
    }

    public async Task<Result<StoredSetting<T>>> SaveAsync<T>(SettingSection<T> section, Guid? workspaceId, T value, Guid? expectedChangeToken,
        string actor, CancellationToken ct) where T : class
    {
        CheckScope(section, workspaceId);
        var json = JsonSerializer.Serialize(value, Json);
        var row = await settings.FindAsync(workspaceId, section.Key, ct);
        T previous;
        if (row is null)
        {
            previous = section.Defaults;
            row = new Setting(workspaceId, section.Key, json, actor, Now);
            await settings.AddAsync(row, ct);
            // A concurrent first save won the unique key index: this save was based on an older read.
            if (!await settings.TrySaveAsync(ct)) return CommonErrors.ConcurrencyConflict;
        }
        else
        {
            if (expectedChangeToken is { } token && token != row.ChangeToken) return CommonErrors.ConcurrencyConflict;
            previous = Read(section, row);
            // The concurrency token also refuses a save racing this one (409 from the exception handler).
            if (row.SetValue(json, actor, Now)) await settings.SaveChangesAsync(ct);
        }

        var fields = ChangedFields(previous, value);
        if (fields.Count > 0) await audit.RecordAsync(SettingAudit.Updated(row, fields), ct);
        return new StoredSetting<T>(value, row.ChangeToken);
    }

    /// <summary>The saved fields over the defaults; the section's <c>Unreadable</c> (else the defaults) when the row does not parse or fails its check.</summary>
    private T Read<T>(SettingSection<T> section, Setting row) where T : class
    {
        var unreadable = section.Unreadable ?? section.Defaults;
        try
        {
            var merged = JsonSerializer.SerializeToNode(section.Defaults, Json)!.AsObject();
            if (JsonNode.Parse(row.Value) is not JsonObject saved) throw new JsonException("Not a JSON object.");
            foreach (var (name, node) in saved)
                merged[name] = node?.DeepClone();
            var value = merged.Deserialize<T>(Json);
            if (value is not null && (section.IsValid?.Invoke(value) ?? true)) return value;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            logger.LogWarning(error, "Settings section {Key} does not parse; {Value} applies", row.Key, unreadable);
            return unreadable;
        }

        logger.LogWarning("Settings section {Key} is not valid; {Value} applies", row.Key, unreadable);
        return unreadable;
    }

    private static List<string> ChangedFields<T>(T previous, T next)
    {
        var before = JsonSerializer.SerializeToNode(previous, Json)!.AsObject();
        var after = JsonSerializer.SerializeToNode(next, Json)!.AsObject();
        return after.Where(p => !JsonNode.DeepEquals(p.Value, before[p.Key])).Select(p => p.Key).ToList();
    }

    private static void CheckScope<T>(SettingSection<T> section, Guid? workspaceId) where T : class
    {
        if ((section.Scope == SettingScope.Workspace) != workspaceId.HasValue)
            throw new ArgumentException($"Section '{section.Key}' is {section.Scope}-scoped.", nameof(workspaceId));
    }
}

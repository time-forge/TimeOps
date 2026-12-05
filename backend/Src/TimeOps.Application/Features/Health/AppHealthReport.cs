using System.Text.Json;
using TimeOps.Contracts.Health;
using TimeOps.Domains.Entities;
using DomainKind = TimeOps.Domains.Entities.AppHealthKind;
using DomainReason = TimeOps.Domains.Entities.AppHealthReason;
using DomainState = TimeOps.Domains.Entities.AppHealthState;

namespace TimeOps.Application.Features.Health;

/// <summary>
/// One check's outcome, already within the stored limits: build it with <see cref="Create"/>, the one place that bounds
/// the message and the metadata (<see cref="AppHealthRecord"/> max lengths).
/// </summary>
public sealed record AppHealthReport(
    DomainKind Kind,
    Guid WorkspaceId,
    Guid AppId,
    DomainState State,
    DomainReason Reason,
    string? Message,
    string? MetadataJson)
{
    private const string Ellipsis = "…";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="objects">Failing / missing objects (<c>Kind/namespace/name: message</c>); the first ones are kept.</param>
    public static AppHealthReport Create(DomainKind kind, Guid workspaceId, Guid appId, DomainState state, DomainReason reason, string? message,
        Guid? clusterId = null, string? ns = null, IEnumerable<string>? objects = null, Guid? dockerHostId = null) =>
        new(kind, workspaceId, appId, state, reason, Bound(message, AppHealthRecord.MessageMaxLength), Metadata(clusterId, ns, objects, dockerHostId));

    /// <summary>Control characters removed (a message may quote remote text), cut with an ellipsis; null when empty.</summary>
    public static string? Bound(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (clean.Length <= maxLength) return clean;
        var keep = maxLength - Ellipsis.Length;
        if (char.IsHighSurrogate(clean[keep - 1])) keep--; // never split a surrogate pair (an emoji in a pod message)
        return clean[..keep] + Ellipsis;
    }

    /// <summary>The metadata JSON within <see cref="AppHealthRecord.MetadataJsonMaxLength"/>: objects dropped from the end until it fits.</summary>
    private static string? Metadata(Guid? clusterId, string? ns, IEnumerable<string>? objects, Guid? dockerHostId)
    {
        var kept = (objects ?? []).Select(o => Bound(o, AppHealthRecord.ObjectTextMaxLength)).OfType<string>()
            .Take(AppHealthRecord.MaxMetadataObjects).ToList();
        if (clusterId is null && ns is null && dockerHostId is null && kept.Count == 0) return null;
        var bounded = Bound(ns, AppHealthRecord.ObjectTextMaxLength);
        while (true)
        {
            var json = JsonSerializer.Serialize(new AppHealthMetadata(clusterId, bounded, kept, dockerHostId), Json);
            if (json.Length <= AppHealthRecord.MetadataJsonMaxLength) return json;
            if (kept.Count == 0) return null;
            kept.RemoveAt(kept.Count - 1);
        }
    }

    public static AppHealthMetadata? ReadMetadata(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<AppHealthMetadata>(json, Json);
}

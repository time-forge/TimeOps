using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TimeOps.Contracts.Audit;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Application.Features.Audit;

public static class AuditMappings
{
    private const char CursorSeparator = '|';
    private const string CursorTimeFormat = "O";

    public static string Label<T>(this T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>A category from its snake-case label (<c>cluster_resource</c>); null when unknown.</summary>
    public static AuditCategory? ParseCategory(string label) =>
        Enum.GetValues<AuditCategory>().Cast<AuditCategory?>().FirstOrDefault(c => c!.Value.Label() == label);

    public static AuditEventResponse ToResponse(this AuditEvent e, IReadOnlyDictionary<Guid, string> clusterNames) =>
        new(e.Id, e.OccurredAt, e.Category.Label(), e.Action, e.Outcome.Label(), e.ActorName, e.ActorUserId, e.ClusterId,
            e.ClusterId is { } id ? clusterNames.GetValueOrDefault(id) : null, e.TargetType, e.TargetKey, e.TargetName, e.Details, e.TraceId);

    /// <summary>Opaque cursor: URL-safe base64 of "occurredAt|id".</summary>
    public static string ToCursor(this AuditEvent last) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{last.OccurredAt.ToString(CursorTimeFormat, CultureInfo.InvariantCulture)}{CursorSeparator}{last.Id}"));

    public static AuditCursor? ParseCursor(string cursor)
    {
        try
        {
            var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor)).Split(CursorSeparator);
            return parts.Length == 2
                   && DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                   && Guid.TryParse(parts[1], out var id)
                ? new AuditCursor(DateTime.SpecifyKind(at, DateTimeKind.Utc), id)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

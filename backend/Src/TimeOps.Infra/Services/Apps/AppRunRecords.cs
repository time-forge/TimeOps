using System.Text.Json;
using System.Text.Json.Serialization;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Apply;

namespace TimeOps.Infra.Services.Apps;

/// <summary>JSON stored on applications and application runs (inventory, steps, object results).</summary>
internal static class AppRunRecords
{
    private const char KeySeparator = '/';
    private const int KeyParts = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private sealed record InventoryEntry(string ApiVersion, string Kind, string? Namespace, string Name);

    private sealed record StoredObjects(bool Truncated, IReadOnlyList<AppRunObjectResponse> Items);

    public static IReadOnlyList<InventoryItem> ReadInventory(string json) =>
        (JsonSerializer.Deserialize<List<InventoryEntry>>(json, Json) ?? []).Select(e => new InventoryItem(e.ApiVersion, e.Kind, e.Namespace, e.Name)).ToList();

    public static bool FitsInventory(IReadOnlyList<InventoryItem> items) =>
        JsonSerializer.Serialize(items.Select(i => new InventoryEntry(i.ApiVersion, i.Kind, i.Namespace, i.Name)), Json).Length <= App.InventoryMaxLength;

    /// <exception cref="InvalidOperationException">More objects than the inventory column holds.</exception>
    public static string WriteInventory(IReadOnlyList<InventoryItem> items)
    {
        var json = JsonSerializer.Serialize(items.Select(i => new InventoryEntry(i.ApiVersion, i.Kind, i.Namespace, i.Name)), Json);
        return json.Length <= App.InventoryMaxLength
            ? json
            : throw new InvalidOperationException($"The application owns too many objects ({items.Count}) to record its inventory.");
    }

    public static IReadOnlyList<string> ReadWarnings(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<string>>(json, Json) ?? [];

    /// <summary>Keeps the first warnings that fit the column.</summary>
    public static string WriteWarnings(IReadOnlyList<string> warnings)
    {
        var kept = warnings.ToList();
        var json = JsonSerializer.Serialize(kept, Json);
        while (json.Length > AppRun.WarningsJsonMaxLength && kept.Count > 0)
        {
            kept.RemoveAt(kept.Count - 1);
            json = JsonSerializer.Serialize(kept, Json);
        }
        return json;
    }

    public static IReadOnlyList<RunStepResponse> ReadSteps(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<RunStepResponse>>(json, Json) ?? [];

    public static string WriteSteps(IReadOnlyList<RunStepResponse> steps) => JsonSerializer.Serialize(steps, Json);

    public static (IReadOnlyList<AppRunObjectResponse> Items, bool Truncated) ReadObjects(string? json)
    {
        if (json is null) return ([], false);
        var stored = JsonSerializer.Deserialize<StoredObjects>(json, Json);
        return stored is null ? ([], false) : (stored.Items, stored.Truncated);
    }

    /// <summary>Drops trailing objects until the JSON fits the column (flagged as truncated).</summary>
    public static string WriteObjects(IReadOnlyList<ObjectResult> results)
    {
        var items = results.Select(ToResponse).ToList();
        var json = JsonSerializer.Serialize(new StoredObjects(false, items), Json);
        while (json.Length > AppRun.ObjectsJsonMaxLength && items.Count > 0)
        {
            items.RemoveRange(items.Count / 2, items.Count - items.Count / 2);
            json = JsonSerializer.Serialize(new StoredObjects(true, items), Json);
        }
        return json;
    }

    public static AppRunCounts Count(IReadOnlyList<ObjectResult> results, bool failed) =>
        new(results.Count(r => r.Action == ObjectAction.Create),
            results.Count(r => r.Action == ObjectAction.Update),
            results.Count(r => r.Action == ObjectAction.Unchanged),
            results.Count(r => r.Action == ObjectAction.Conflict),
            results.Count(r => r.Action is ObjectAction.Prune or ObjectAction.Delete),
            failed ? 1 : 0);

    private static AppRunObjectResponse ToResponse(ObjectResult result)
    {
        var parts = result.Key.Split(KeySeparator, KeyParts);
        var (group, kind, ns, name) = parts.Length == KeyParts ? (parts[0], parts[1], parts[2], parts[3]) : ("", result.Key, "", result.Key);
        return new AppRunObjectResponse(result.Key, group.Length == 0 ? null : group, kind, ns.Length == 0 ? null : ns, name,
            Enum.Parse<AppObjectAction>(result.Action.ToString()), result.ChangedPaths, result.Message);
    }
}

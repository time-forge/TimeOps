using System.Text.Json;
using TimeOps.Sources.Cache;

namespace TimeOps.Sources.Snapshots;

/// <summary><c>work/&lt;kind&gt;-&lt;id&gt;/.owner</c>: who a work directory belongs to and when it was created.</summary>
internal static class OwnerFile
{
    private sealed record Content(string Kind, Guid Id, DateTime CreatedAt);

    public static Task WriteAsync(string workDir, WorkOwner owner, DateTime createdAt, CancellationToken ct) =>
        File.WriteAllTextAsync(Path.Combine(workDir, CacheLayout.OwnerFile), JsonSerializer.Serialize(new Content(owner.Kind, owner.Id, createdAt)), ct);

    /// <summary>Null when the file is missing or unreadable (prune deletes such directories).</summary>
    public static async Task<(WorkOwner Owner, DateTime CreatedAt)?> TryReadAsync(string workDir, CancellationToken ct)
    {
        try
        {
            var path = Path.Combine(workDir, CacheLayout.OwnerFile);
            if (!File.Exists(path)) return null;
            var content = JsonSerializer.Deserialize<Content>(await File.ReadAllTextAsync(path, ct));
            return content is null ? null : (new WorkOwner(content.Kind, content.Id), DateTime.SpecifyKind(content.CreatedAt, DateTimeKind.Utc));
        }
        catch (Exception error) when (error is IOException or JsonException or SourceException)
        {
            return null;
        }
    }
}

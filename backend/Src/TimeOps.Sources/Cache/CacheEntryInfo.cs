using System.Text.Json;

namespace TimeOps.Sources.Cache;

/// <summary>What prune needs about a cache entry (<c>repos/&lt;key&gt;/.timeops</c>). Never holds credentials.</summary>
internal sealed record CacheEntryInfo(string NormalizedUrl, string Scope, DateTime LastUsedAt, DateTime? LastGcAt)
{
    public static CacheEntryInfo? TryRead(string repoDir)
    {
        try
        {
            var path = Path.Combine(repoDir, CacheLayout.Info);
            return File.Exists(path) ? JsonSerializer.Deserialize<CacheEntryInfo>(File.ReadAllText(path)) : null;
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            return null;
        }
    }

    public void Write(string repoDir) => File.WriteAllText(Path.Combine(repoDir, CacheLayout.Info), JsonSerializer.Serialize(this));
}

using System.Reflection;

namespace TimeOps.Provisioning.Profiles;

/// <summary>Built-in profiles, embedded in this assembly. A broken one fails at load (startup).</summary>
public sealed class ProfileCatalog
{
    private const string ResourcePrefix = "TimeOps.Provisioning.Profiles.";
    private const string ResourceSuffix = ".yaml";

    private readonly Dictionary<string, Profile> _byName;
    private readonly Dictionary<string, string> _yaml;

    private ProfileCatalog(IReadOnlyList<(Profile Profile, string Yaml)> profiles)
    {
        _byName = profiles.ToDictionary(p => p.Profile.Name, p => p.Profile, StringComparer.Ordinal);
        _yaml = profiles.ToDictionary(p => p.Profile.Name, p => p.Yaml, StringComparer.Ordinal);
        All = _byName.Values.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<Profile> All { get; }

    public Profile? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The embedded file as written (served as a template).</summary>
    public string? FindYaml(string name) => _yaml.GetValueOrDefault(name);

    public static ProfileCatalog LoadBuiltIns()
    {
        var assembly = typeof(ProfileCatalog).Assembly;
        var profiles = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            .Select(n => Read(assembly, n) is var yaml ? (Profile: ProfileParser.Parse(yaml, n[ResourcePrefix.Length..]), Yaml: yaml) : default)
            .ToList();
        var duplicate = profiles.GroupBy(p => p.Profile.Name).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new ProfileFormatException($"Two built-in profiles are named '{duplicate.Key}'.");
        return new ProfileCatalog(profiles);
    }

    private static string Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

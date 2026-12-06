namespace TimeOps.Provisioning.Modules;

/// <summary>The modules a profile may use, by name (the common module names).</summary>
public static class ModuleCatalog
{
    private static readonly Dictionary<string, IModule> Modules = new IModule[]
    {
        new ShellModule(),
        new PackageModule(),
        new CopyModule(),
        new UfwModule(),
        new HelmModule(),
        new HelmRepositoryModule(),
    }.ToDictionary(m => m.Name, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Names => Modules.Keys;

    public static IModule? Find(string name) => Modules.GetValueOrDefault(name);
}

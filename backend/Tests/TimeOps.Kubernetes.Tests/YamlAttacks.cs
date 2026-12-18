using System.Text;

namespace TimeOps.Kubernetes.Tests;

/// <summary>Hostile YAML documents for the parsing-limit tests (SEC-57).</summary>
public static class YamlAttacks
{
    /// <summary><paramref name="depth"/> nested flow sequences: <c>[[[ ]]]</c>.</summary>
    public static string FlowNesting(int depth) => new string('[', depth) + new string(']', depth) + "\n";

    /// <summary><paramref name="depth"/> nested block mappings, the innermost holding a scalar.</summary>
    public static string BlockNesting(int depth)
    {
        var yaml = new StringBuilder();
        for (var i = 0; i < depth; i++) yaml.Append(' ', i).Append("a:").Append(i == depth - 1 ? " x\n" : "\n");
        return yaml.ToString();
    }

    /// <summary>"Billion laughs": <paramref name="levels"/> anchors, each a list of ten aliases of the one before.</summary>
    public static string AliasBomb(int levels, string leaf = "lol")
    {
        var yaml = new StringBuilder($"l0: &l0 [{string.Join(",", Enumerable.Repeat($"\"{leaf}\"", 10))}]\n");
        for (var i = 1; i <= levels; i++) yaml.Append($"l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        return yaml.ToString();
    }

    /// <summary>The same bomb written top down: every alias names an anchor defined after it.</summary>
    public static string AliasBombTopDown(int levels, string leaf = "lol")
    {
        var yaml = new StringBuilder("z:\n");
        for (var i = levels; i >= 1; i--) yaml.Append($"  l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        return yaml.Append($"  l0: &l0 [{string.Join(",", Enumerable.Repeat($"\"{leaf}\"", 10))}]\n").ToString();
    }
}

using TimeOps.Provisioning.Modules;

namespace TimeOps.Provisioning.Tests;

/// <summary>Answers module phases from a script (phase → queue of (exit, output)); records every call.</summary>
internal sealed class FakeModuleShell : IModuleShell
{
    private readonly Dictionary<string, Queue<(int Exit, string Output)>> _answers = new(StringComparer.Ordinal);

    public List<(string Phase, string Script, IReadOnlyDictionary<string, string> Env)> Calls { get; } = [];

    public FakeModuleShell On(string phase, int exit, string output = "")
    {
        if (!_answers.TryGetValue(phase, out var queue)) _answers[phase] = queue = new Queue<(int, string)>();
        queue.Enqueue((exit, output));
        return this;
    }

    public IEnumerable<string> Phases => Calls.Select(c => c.Phase);

    public Task<(int Exit, string StdOut)> RunAsync(string phase, string script, IReadOnlyDictionary<string, string> env, CancellationToken ct)
    {
        Calls.Add((phase, script, new Dictionary<string, string>(env)));
        if (!_answers.TryGetValue(phase, out var queue) || queue.Count == 0)
            throw new InvalidOperationException($"No answer scripted for phase '{phase}'.");
        var answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return Task.FromResult((answer.Exit, answer.Output));
    }
}

internal static class ModuleTestArgs
{
    public static ModuleArgs Of(string module, params (string Key, object? Value)[] values) =>
        new(values.ToDictionary(v => v.Key, v => v.Value), "t.yaml", $"spec.steps[0].module.{module}");

    public static Func<string, string> Expand(params (string Name, string Value)[] env)
    {
        var map = env.ToDictionary(e => e.Name, e => e.Value, StringComparer.Ordinal);
        return text => ValueExpander.Expand(text, map);
    }
}

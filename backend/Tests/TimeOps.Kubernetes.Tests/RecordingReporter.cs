using TimeOps.Kubernetes.Apply;

namespace TimeOps.Kubernetes.Tests;

internal sealed class RecordingReporter : IApplyReporter
{
    public List<string> Lines { get; } = [];

    public List<string> Steps { get; } = [];

    public void Line(string text) => Lines.Add(text);

    public Task StepAsync(string name, CancellationToken ct)
    {
        Steps.Add(name);
        return Task.CompletedTask;
    }
}

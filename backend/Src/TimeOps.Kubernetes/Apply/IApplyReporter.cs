namespace TimeOps.Kubernetes.Apply;

/// <summary>Where the applier reports progress. Lines never contain values or Secret data.</summary>
public interface IApplyReporter
{
    void Line(string text);

    /// <summary>A new step starts (one of <see cref="ApplySteps"/>); the previous one is finished.</summary>
    Task StepAsync(string name, CancellationToken ct);
}

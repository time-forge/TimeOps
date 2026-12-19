using TimeOps.Contracts.Runs;
using TimeOps.Infra.Services.Runs;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

/// <summary>The in-process helpers of running runs: calls about a run this process does not run change nothing.</summary>
public sealed class RunInfrastructureTests
{
    [Fact]
    public void Cancel_RunNotHere_IsFalse_RunningHere_CancelsIt()
    {
        var cancellation = new InMemoryRunCancellation();
        var runId = Guid.NewGuid();

        Assert.False(cancellation.Cancel(runId));
        Assert.False(cancellation.WasCancelledByUser(runId));

        var running = cancellation.Register(runId, TestContext.Current.CancellationToken);
        Assert.True(cancellation.Cancel(runId));
        Assert.True(running.IsCancellationRequested);
        Assert.True(cancellation.WasCancelledByUser(runId));

        cancellation.Unregister(runId);
        Assert.False(cancellation.Cancel(runId));
    }

    [Fact]
    public void LogBuffer_Flushed_DropsStoredLinesOnly()
    {
        var buffer = new InMemoryRunLogBuffer();
        var runId = Guid.NewGuid();
        buffer.Flushed(runId, 10); // nothing buffered yet
        buffer.Append(runId, new RunLogLine(1, null, "one"));
        buffer.Append(runId, new RunLogLine(2, null, "two"));

        buffer.Flushed(runId, 1);

        Assert.Equal(["two"], buffer.After(runId, 0).Select(l => l.Text));
    }
}

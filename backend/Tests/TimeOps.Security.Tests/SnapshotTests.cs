using Xunit;

namespace TimeOps.Security.Tests;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Value_BeforeTheFirstLoad_IsTheInitialOne() =>
        Assert.Equal("initial", new Snapshot<string>("initial", _ => Task.FromResult("loaded")).Value);

    [Fact]
    public async Task Reload_ReplacesTheValue()
    {
        var loads = 0;
        var snapshot = new Snapshot<string>("initial", _ => Task.FromResult($"load {++loads}"));

        await snapshot.ReloadAsync(Ct);
        Assert.Equal("load 1", snapshot.Value);
        await snapshot.ReloadAsync(Ct);
        Assert.Equal("load 2", snapshot.Value);
    }

    [Fact]
    public async Task Reload_ThatFails_KeepsTheLastValueAndTellsTheCaller()
    {
        var fail = false;
        var snapshot = new Snapshot<string>("initial", _ => fail ? throw new IOException("down") : Task.FromResult("loaded"));
        await snapshot.ReloadAsync(Ct);

        fail = true;
        await Assert.ThrowsAsync<IOException>(() => snapshot.ReloadAsync(Ct));
        Assert.Equal("loaded", snapshot.Value);

        fail = false;
        await snapshot.ReloadAsync(Ct); // a failure does not block the next reload
    }

    [Fact]
    public async Task Reload_WhileAnOlderOneRuns_EndsWithTheNewestValue()
    {
        // The periodic refresh read the old rules; a save must not be overwritten by it when it finishes late.
        var stored = "old";
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var first = true;
        var snapshot = new Snapshot<string>("initial", async _ =>
        {
            var read = stored;
            if (!first) return read;
            first = false;
            started.SetResult();
            await release.Task;
            return read;
        });

        var refresh = snapshot.ReloadAsync(Ct);
        await started.Task;
        stored = "new";
        var afterSave = snapshot.ReloadAsync(Ct);
        release.SetResult();
        await Task.WhenAll(refresh, afterSave);

        Assert.Equal("new", snapshot.Value);
    }
}

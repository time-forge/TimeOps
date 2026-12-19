using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Builds;

/// <summary>The invariants <see cref="BuildRun"/> keeps by itself, behind the validators.</summary>
public sealed class BuildRunGuardTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static readonly BuildRunInputs PathInputs = new(BuildSourceKind.Path, default, null, null, null, "/srv/web", Guid.NewGuid(), "builder",
        BuildRun.DefaultDockerfile, BuildRun.RootContext, "web", null, false, BuildRun.DefaultTimeoutSeconds);

    private static BuildRun New(BuildRunInputs? inputs = null, Guid? workspace = null, string actor = "tester") =>
        new(workspace ?? Guid.NewGuid(), inputs ?? PathInputs, actor, Now);

    [Fact]
    public void New_SourceWithoutWhatItsKindNeeds_Throws()
    {
        var repository = PathInputs with { SourceKind = BuildSourceKind.Repository, SourcePath = null, RepositoryId = Guid.NewGuid(), Revision = "main" };

        Assert.Equal("main", New(repository).Revision);
        Assert.Throws<ArgumentException>(() => New(repository with { RepositoryId = null }));
        Assert.Throws<ArgumentException>(() => New(repository with { Revision = " " }));
        Assert.Throws<ArgumentException>(() => New(PathInputs with { SourcePath = " " }));
        Assert.Throws<ArgumentException>(() => New(workspace: Guid.Empty));
    }

    [Fact]
    public void IsActive_UntilItIsFinished()
    {
        var run = New();
        Assert.True(run.IsActive);

        run.Finish(RunStatus.Succeeded, null, Now);

        Assert.False(run.IsActive);
        Assert.Null(run.ErrorMessage);
    }

    [Theory]
    [InlineData(RunStatus.Queued)]
    [InlineData(RunStatus.Running)]
    public void Finish_WithAnActiveStatus_Throws(RunStatus status) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => New().Finish(status, null, Now));

    [Fact]
    public void Finish_LongError_IsCutToTheColumn()
    {
        var run = New();

        run.Finish(RunStatus.Failed, new string('e', BuildRun.ErrorMessageMaxLength + 1), Now);

        Assert.Equal(BuildRun.ErrorMessageMaxLength, run.ErrorMessage!.Length);
    }
}

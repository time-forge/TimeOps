using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Apps;

/// <summary>
/// <see cref="AppRun"/>: which revision a repeated run counts as configured ("source changed" compares with it), and the
/// invariants it keeps by itself.
/// </summary>
public sealed class AppRunTests
{
    private const string Branch = "main";
    private const string OldBranch = "release";
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static App GitApp() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "web", "default", AppSourceType.Git, null, null, null, null, null, false, false, 300, "tester", Now,
            new AppGitSource(Guid.NewGuid(), null, Branch, []));

    private static App HelmApp() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "web", "default", AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null, false,
            false, 300, "tester", Now);

    private static AppRun Run(App app, AppRunMode mode = AppRunMode.Apply, string revision = OldBranch, string? configured = null, string? commit = null)
    {
        var snapshot = new AppSnapshot(app.SourceType, app.RepoUrl, app.Chart, app.Version, null, null, null, App.EmptyList, App.EmptyList,
            app.SourceRepositoryId, null, revision, App.EmptyList);
        var run = new AppRun(app, mode, snapshot, "tester", Now, configured);
        if (commit is not null) run.RecordCommit(commit, null, null);
        return run;
    }

    [Fact]
    public void ConfiguredRevision_FromTheApplication_IsItsRevision_OnlyForGit()
    {
        Assert.Equal(Branch, AppRun.ConfiguredRevisionFor(GitApp(), null, false));
        Assert.Null(AppRun.ConfiguredRevisionFor(HelmApp(), null, false));
        Assert.Null(AppRun.ConfiguredRevisionFor(GitApp(), Run(HelmApp()), true));
    }

    [Fact]
    public void ConfiguredRevision_FromAnOlderApply_IsTheCommitItDeployed()
    {
        var app = GitApp();

        Assert.Equal(Sha, AppRun.ConfiguredRevisionFor(app, Run(app, commit: Sha), fromIsCurrentApply: false));
        Assert.Equal(OldBranch, AppRun.ConfiguredRevisionFor(app, Run(app), fromIsCurrentApply: false));
    }

    [Fact]
    public void ConfiguredRevision_FromThePlanOrTheCurrentApply_IsKept()
    {
        var app = GitApp();

        Assert.Equal(OldBranch, AppRun.ConfiguredRevisionFor(app, Run(app, revision: Sha, configured: OldBranch, commit: Sha), fromIsCurrentApply: true));
        Assert.Equal(OldBranch, AppRun.ConfiguredRevisionFor(app, Run(app, AppRunMode.Plan, Sha, OldBranch, Sha), fromIsCurrentApply: false));
    }

    /// <summary>Runs from before the column was added: only a pinned commit points back to the application's revision.</summary>
    [Fact]
    public void ConfiguredRevision_FromARunWithoutOne_FallsBack()
    {
        var app = GitApp();

        Assert.Equal(Branch, AppRun.ConfiguredRevisionFor(app, Run(app, revision: Sha, commit: Sha), fromIsCurrentApply: true));
        Assert.Equal(OldBranch, AppRun.ConfiguredRevisionFor(app, Run(app, commit: Sha), fromIsCurrentApply: true));
        Assert.Equal(OldBranch, AppRun.ConfiguredRevisionFor(app, Run(app), fromIsCurrentApply: true));
    }

    [Fact]
    public void RecordCommit_LongRefAndSubject_AreCut()
    {
        var run = Run(GitApp());

        run.RecordCommit(Sha, new string('r', AppRun.CommitRefMaxLength + 1), new string('s', AppRun.CommitSubjectMaxLength + 1));

        Assert.Equal((AppRun.CommitRefMaxLength, AppRun.CommitSubjectMaxLength), (run.CommitRef!.Length, run.CommitSubject!.Length));
    }

    [Fact]
    public void Finish_ActiveStatus_Throws_LongError_IsCut()
    {
        var run = Run(GitApp());
        Assert.True(run.IsActive);
        Assert.Throws<ArgumentOutOfRangeException>(() => run.Finish(RunStatus.Queued, null, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.Finish(RunStatus.Running, null, Now));

        run.Finish(RunStatus.Failed, new string('e', AppRun.ErrorMessageMaxLength + 1), Now);

        Assert.Equal((false, AppRun.ErrorMessageMaxLength), (run.IsActive, run.ErrorMessage!.Length));
    }
}

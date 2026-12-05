using System.Text.Json;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Health;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Health;
using TimeOps.Domains.Entities;
using Xunit;
using DomainReason = TimeOps.Domains.Entities.AppHealthReason;
using DomainState = TimeOps.Domains.Entities.AppHealthState;
using AppHealthKind = TimeOps.Domains.Entities.AppHealthKind;

namespace TimeOps.IntegrationTests.FeatureTests.HealthTest;

/// <summary>The spec's classification table (ClusterAppHealth) and the stored limits (AppHealthReport.Create).</summary>
public sealed class AppHealthClassificationTests
{
    private static readonly Guid Ws = Guid.NewGuid();
    private static readonly Guid AppId = Guid.NewGuid();
    private static readonly Guid ClusterId = Guid.NewGuid();
    private const string Ns = "shop";

    private static AppResourceNodeResponse Node(string kind, string name, AppHealth health, bool managed, string? message = null) =>
        new(name, "v1", kind, Ns, name, [], managed, null, health, message, null, null, null, null, null, [], null, [], [], []);

    private static AppHealthReport Tree(AppHealth health, params AppResourceNodeResponse[] nodes) =>
        ClusterAppHealth.FromTree(Ws, AppId, ClusterId, Ns, new AppResourceTreeResponse(health, nodes, false));

    [Fact]
    public void Healthy_Progressing_Suspended_KeepTheTreesState()
    {
        Assert.Equal((DomainState.Healthy, DomainReason.Ok), (Tree(AppHealth.Healthy, Node("Deployment", "web", AppHealth.Healthy, true)) is var h ? (h.State, h.Reason) : default));
        var progressing = Tree(AppHealth.Progressing, Node("Deployment", "web", AppHealth.Progressing, true, "1/2 ready"));
        Assert.Equal((DomainState.Progressing, DomainReason.Progressing, "Deployment/web: 1/2 ready"), (progressing.State, progressing.Reason, progressing.Message));
        Assert.Equal(DomainState.Suspended, Tree(AppHealth.Suspended, Node("CronJob", "c", AppHealth.Suspended, true)).State);
    }

    [Fact]
    public void ACrashingChildPod_IsPodFailing_EvenWhenTheTreeIsHealthy()
    {
        var report = Tree(AppHealth.Healthy, Node("Deployment", "web", AppHealth.Healthy, true), Node("Pod", "web-1", AppHealth.Degraded, false, "CrashLoopBackOff"));

        Assert.Equal((DomainState.Degraded, DomainReason.PodFailing, "Pod/web-1: CrashLoopBackOff"), (report.State, report.Reason, report.Message));
        var metadata = AppHealthReport.ReadMetadata(report.MetadataJson)!;
        Assert.Equal((ClusterId, Ns), (metadata.ClusterId, metadata.Namespace));
        Assert.Equal(["Pod/shop/web-1: CrashLoopBackOff"], metadata.Objects);
    }

    [Fact]
    public void DegradedWithoutPod_IsObjectFailing_MissingIsObjectMissing_NothingDeployedIsNotDeployed()
    {
        Assert.Equal(DomainReason.ObjectFailing, Tree(AppHealth.Degraded, Node("Job", "migrate", AppHealth.Degraded, true, "BackoffLimitExceeded")).Reason);
        var missing = Tree(AppHealth.Missing, Node("Service", "web", AppHealth.Missing, true));
        Assert.Equal((DomainState.Missing, DomainReason.ObjectMissing), (missing.State, missing.Reason));
        Assert.Equal(["Service/shop/web"], AppHealthReport.ReadMetadata(missing.MetadataJson)!.Objects);
        Assert.Equal((DomainState.NotDeployed, DomainReason.NotDeployed), (Tree(AppHealth.Missing).State, Tree(AppHealth.Missing).Reason));
        Assert.Equal((DomainState.Unknown, DomainReason.CheckFailed), (Tree(AppHealth.Unknown, Node("Foo", "x", AppHealth.Unknown, true)) is var u ? (u.State, u.Reason) : default));
    }

    [Fact]
    public void Errors_AreClassifiedByCode_AndADeletedAppHasNoReport()
    {
        AppHealthReport? From(AppError error) => ClusterAppHealth.FromError(Ws, AppId, ClusterId, Ns, error);

        Assert.Equal(DomainReason.ClusterUnreachable, From(ClusterErrors.Unreachable("down"))!.Reason);
        Assert.Equal(DomainReason.ClusterUnreachable, From(ClusterErrors.KubeconfigUnreadable("bad"))!.Reason);
        Assert.Equal((DomainState.Unknown, DomainReason.Forbidden, "no"), From(ClusterResourceErrors.Forbidden("no")) is var f ? (f!.State, f.Reason, f.Message) : default);
        Assert.Equal(DomainReason.CheckFailed, From(ClusterErrors.NotFound(ClusterId))!.Reason);
        Assert.Null(From(AppErrors.NotFound(AppId)));
    }

    [Fact]
    public void Create_BoundsTheMessageAndTheMetadata()
    {
        var message = "line\u001b[31m" + new string('m', 5000);
        var objects = Enumerable.Range(0, 50).Select(i => $"Pod/{Ns}/p-{i}: " + new string('x', 1000));

        var report = AppHealthReport.Create(AppHealthKind.ClusterApplication, Ws, AppId, DomainState.Degraded, DomainReason.PodFailing, message,
            ClusterId, Ns, objects);

        Assert.Equal(AppHealthRecord.MessageMaxLength, report.Message!.Length);
        Assert.EndsWith("…", report.Message);
        Assert.DoesNotContain('\u001b', report.Message);
        Assert.True(report.MetadataJson!.Length <= AppHealthRecord.MetadataJsonMaxLength);
        var metadata = JsonSerializer.Deserialize<AppHealthMetadata>(report.MetadataJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.InRange(metadata.Objects.Count, 1, AppHealthRecord.MaxMetadataObjects);
        Assert.All(metadata.Objects, o => Assert.True(o.Length <= AppHealthRecord.ObjectTextMaxLength));
        Assert.Null(AppHealthReport.Create(AppHealthKind.ClusterApplication, Ws, AppId, DomainState.Healthy, DomainReason.Ok, "  ").Message);
    }

    [Fact]
    public void Record_ChangedAtMovesOnlyOnAStateChange_FailuresCountAndReset()
    {
        var t0 = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        var record = new AppHealthRecord(Ws, AppHealthKind.ClusterApplication, AppId, t0);

        Assert.True(record.Record(DomainState.Degraded, DomainReason.PodFailing, null, null, t0.AddMinutes(1)));
        Assert.False(record.Record(DomainState.Degraded, DomainReason.PodFailing, null, null, t0.AddMinutes(2)));
        Assert.Equal((t0.AddMinutes(1), t0.AddMinutes(2), 2), (record.ChangedAt, record.CheckedAt, record.ConsecutiveFailures));
        Assert.True(record.Record(DomainState.Healthy, DomainReason.Ok, null, null, t0.AddMinutes(3)));
        Assert.Equal((t0.AddMinutes(3), 0), (record.ChangedAt, record.ConsecutiveFailures));
    }
}

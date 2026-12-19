using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Clusters;

/// <summary>The invariants <see cref="Cluster"/> keeps by itself: what each source may do, and text cut to its column.</summary>
public sealed class ClusterGuardTests
{
    private const string Actor = "tester";
    private const string Ciphertext = "dp1:kubeconfig";
    private const string Api = "https://203.0.113.10:6443";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static Cluster FromServer() => new(Guid.NewGuid(), "prod", Guid.NewGuid(), Actor, Now);

    private static Cluster Imported(string? apiServer = Api) =>
        Cluster.Import(Guid.NewGuid(), "prod", Ciphertext, apiServer, "default", false, Actor, Now);

    [Fact]
    public void New_MissingIds_Throws()
    {
        Assert.Throws<ArgumentException>(() => new Cluster(Guid.Empty, "prod", Guid.NewGuid(), Actor, Now));
        Assert.Throws<ArgumentException>(() => new Cluster(Guid.NewGuid(), "prod", Guid.Empty, Actor, Now));
        Assert.Throws<ArgumentException>(() => Cluster.Import(Guid.Empty, "prod", Ciphertext, Api, "default", false, Actor, Now));
    }

    [Fact]
    public void Kubeconfig_OnlyTheWayOfItsSource()
    {
        Assert.Throws<InvalidOperationException>(() => FromServer().ReplaceKubeconfig(Ciphertext, Api, "default", false, Actor, Now));
        Assert.Throws<InvalidOperationException>(() => Imported().StoreServerKubeconfig(Ciphertext, Api, "default", false, Actor, Now));
        Assert.Throws<InvalidOperationException>(() => Imported().MoveServerApi(Api));
    }

    [Fact]
    public void Import_BlankApiServer_IsNone()
    {
        Assert.Null(Imported(" ").ApiServer);
        Assert.Equal(Api, Imported($" {Api} ").ApiServer);
    }

    [Fact]
    public void RecordedText_IsCutToTheColumn()
    {
        var cluster = Imported();

        cluster.RecordReachable(new string('v', Cluster.KubeVersionMaxLength + 1), Now);
        Assert.Equal(Cluster.KubeVersionMaxLength, cluster.KubeVersion!.Length);

        cluster.RecordUnreachable(new string('r', Cluster.StatusReasonMaxLength + 1), Now);
        Assert.Equal((ClusterStatus.Unreachable, Cluster.StatusReasonMaxLength), (cluster.Status, cluster.StatusReason!.Length));
    }
}

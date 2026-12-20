using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Docker;

/// <summary>
/// The invariants <see cref="DockerApp"/> keeps by itself, behind the validators: a value no request can send (the validator
/// refuses it first) must still never reach the entity.
/// </summary>
public sealed class DockerAppGuardTests
{
    private const string Actor = "tester";
    private const string Compose = "dp1:compose";
    private const int Timeout = 300;

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Host = Guid.NewGuid();

    private static DockerApp NewApp(DockerAppRole role = DockerAppRole.App) => new(Workspace, Host, "web", Compose, Timeout, Actor, Now, role);

    private static DockerApp NewTemplateApp()
    {
        var app = NewApp();
        app.SetTemplate("postgres", 1, "{}", "[]", templateValuesCiphertext: null);
        return app;
    }

    private static DockerAppDomain AddDomain(DockerApp app, string host, Guid? redirectTo = null) =>
        app.AddDomain(Hostname.Parse(host), "/", false, "web", 80, true, redirectTo, false, Actor, Now);

    [Fact]
    public void New_MissingIdsOrInvalidNames_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DockerApp(Guid.Empty, Host, "web", Compose, Timeout, Actor, Now));
        Assert.Throws<ArgumentException>(() => new DockerApp(Workspace, Guid.Empty, "web", Compose, Timeout, Actor, Now));
        Assert.Throws<ArgumentException>(() => new DockerApp(Workspace, Host, "Web_App", Compose, Timeout, Actor, Now));
        Assert.Throws<ArgumentException>(() => new DockerApp(Workspace, Host, "web", Compose, Timeout, Actor, Now, composeProject: "-web"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-web")]
    [InlineData("web-")]
    [InlineData("Web")]
    public void IsValidName_NotALowercaseDnsLabel_IsFalse(string? name) => Assert.False(DockerApp.IsValidName(name));

    [Fact]
    public void IsValidName_LongestLabel_IsTrue_OneMore_IsFalse()
    {
        Assert.True(DockerApp.IsValidName(new string('a', DockerApp.NameMaxLength)));
        Assert.False(DockerApp.IsValidName(new string('a', DockerApp.NameMaxLength + 1)));
    }

    [Fact]
    public void SetLimits_NotATemplateApplication_Throws() =>
        Assert.Throws<InvalidOperationException>(() => NewApp().SetLimits(memoryLimitMib: 256, cpuLimitMillicores: null));

    [Fact]
    public void SetLimits_NotATemplateApplication_WithoutLimits_IsAllowed()
    {
        var app = NewApp();
        app.SetLimits(null, null);
        Assert.Null(app.MemoryLimitMib);
    }

    [Fact]
    public void SetLimits_EachValueOutOfRange_Throws()
    {
        var app = NewTemplateApp();

        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(DockerApp.MinMemoryLimitMib - 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(null, DockerApp.MinCpuLimitMillicores + 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(256, null, memoryReservationMib: 512));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(256, null, memoryReservationMib: DockerApp.MinMemoryLimitMib - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(null, null, memorySwapMib: 128));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(256, null, memorySwapMib: -2));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(null, null, cpuShares: DockerApp.MinCpuShares - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => app.SetLimits(null, null, cpuset: "3-1"));
    }

    [Fact]
    public void SetLimits_ValuesAtTheEdges_AreKept()
    {
        var app = NewTemplateApp();

        app.SetLimits(256, DockerApp.MaxCpuLimitMillicores, memoryReservationMib: 256, memorySwapMib: DockerApp.UnlimitedSwap,
            cpuShares: DockerApp.MaxCpuShares, cpuset: "0-3,5");

        Assert.Equal((256, DockerApp.MaxCpuLimitMillicores, 256, DockerApp.UnlimitedSwap, DockerApp.MaxCpuShares, "0-3,5"),
            (app.MemoryLimitMib, app.CpuLimitMillicores, app.MemoryReservationMib, app.MemorySwapMib, app.CpuShares, app.Cpuset));
    }

    [Fact]
    public void LimitRules_JustOverTheMaximum_AreInvalid()
    {
        Assert.False(DockerApp.IsValidSwap(DockerApp.MaxMemoryLimitMib + 1));
        Assert.False(DockerApp.IsValidCpuLimit(DockerApp.MaxCpuLimitMillicores + DockerApp.CpuLimitStepMillicores));
        Assert.False(DockerApp.IsValidMemoryLimit(DockerApp.MaxMemoryLimitMib + 1));
        Assert.False(DockerApp.IsValidCpuShares(DockerApp.MaxCpuShares + 1));
    }

    [Fact]
    public void SetVariableGroups_Repeated_Throws() =>
        Assert.Throws<ArgumentException>(() => NewApp().SetVariableGroups([Workspace, Workspace]));

    [Fact]
    public void SetSecretRefs_TooMany_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NewApp().SetSecretRefs([.. Enumerable.Range(0, App.MaxSecretNames + 1).Select(i => $"NAME_{i}")]));

    [Fact]
    public void SetEnvironment_EmptyId_OrSystemApplication_Throws()
    {
        Assert.Throws<ArgumentException>(() => NewApp().SetEnvironment(Guid.Empty));
        Assert.Throws<InvalidOperationException>(() => NewApp(DockerAppRole.Proxy).SetEnvironment(Guid.NewGuid()));

        var proxy = NewApp(DockerAppRole.Proxy);
        proxy.SetEnvironment(null);
        Assert.Null(proxy.EnvironmentId);
    }

    [Fact]
    public void RecordExternal_NotTheInstanceApplication_Throws() =>
        Assert.Throws<InvalidOperationException>(() => NewApp().RecordExternal());

    [Fact]
    public void AddDomain_ToTheProxy_Throws() =>
        Assert.Throws<InvalidOperationException>(() => AddDomain(NewApp(DockerAppRole.Proxy), "shop.example.com"));

    [Fact]
    public void AddDomain_OverTheMaximum_Throws()
    {
        var app = NewApp();
        for (var i = 0; i < DockerApp.MaxDomains; i++) AddDomain(app, $"d{i}.example.com");

        Assert.Throws<InvalidOperationException>(() => AddDomain(app, "one-more.example.com"));
    }

    [Fact]
    public void AddAndUpdateDomain_RedirectToAnUnknownDomain_Throws()
    {
        var app = NewApp();
        var domain = AddDomain(app, "shop.example.com");

        Assert.Throws<ArgumentException>(() => AddDomain(app, "www.example.com", redirectTo: Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => app.UpdateDomain(domain.Id, Hostname.Parse("shop.example.com"), "/", false, "web", 80, true,
            Guid.NewGuid(), Actor, Now));

        var www = AddDomain(app, "www.example.com", redirectTo: domain.Id);
        Assert.Equal(domain.Id, www.RedirectToId);
    }
}

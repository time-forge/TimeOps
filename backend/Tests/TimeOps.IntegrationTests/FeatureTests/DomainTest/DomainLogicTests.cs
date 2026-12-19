using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;
using TimeOps.Infra.DomainNames;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace TimeOps.IntegrationTests.FeatureTests.DomainTest;

/// <summary>The pure parts of domains: DNS rules, record suggestions, generated names, Traefik route files.</summary>
public sealed class DomainLogicTests
{
    private const string Ip = "203.0.113.10";
    private const string Ip6 = "2001:db8::10";
    private static readonly PublicAddresses V4Only = new(Ip, null);

    private static DnsCheckResult Evaluate(string[] a, string[] aaaa, PublicAddresses expected) =>
        DomainDnsChecker.Evaluate(new DnsAnswer(a, aaaa, true), expected, [.. a, .. aaaa]);

    [Fact]
    public void Evaluate_MatchingA_IsOk()
    {
        Assert.Equal(DomainDnsStatus.Ok, Evaluate([Ip], [], V4Only).Status);
        Assert.Equal(DomainDnsStatus.Ok, Evaluate([Ip], [Ip6], new PublicAddresses(Ip, Ip6)).Status);
        Assert.Equal(DomainDnsStatus.Ok, Evaluate([Ip], [], new PublicAddresses(Ip, Ip6)).Status);
    }

    [Fact]
    public void Evaluate_NoRecords_IsMissing()
    {
        var result = Evaluate([], [], V4Only);
        Assert.Equal(DomainDnsStatus.Missing, result.Status);
        Assert.Equal(DomainDnsChecker.MissingHint, result.Hint);
    }

    [Fact]
    public void Evaluate_OtherAddress_IsMismatch()
    {
        Assert.Equal(DomainDnsStatus.Mismatch, Evaluate(["198.51.100.1"], [], V4Only).Status);
        Assert.Equal(DomainDnsStatus.Mismatch, Evaluate([Ip, "198.51.100.1"], [], V4Only).Status);
    }

    [Fact]
    public void Evaluate_StaleAaaaWithoutHostIpv6_IsMismatchWithHint()
    {
        var result = Evaluate([Ip], [Ip6], V4Only);
        Assert.Equal(DomainDnsStatus.Mismatch, result.Status);
        Assert.Equal(DomainDnsChecker.StaleAaaaHint, result.Hint);
    }

    [Fact]
    public void Evaluate_CloudflareAddresses_IsProxied()
    {
        Assert.Equal(DomainDnsStatus.Proxied, Evaluate(["104.16.0.1", "172.67.1.1"], ["2606:4700::1"], V4Only).Status);
    }

    [Fact]
    public void Evaluate_UnknownHostAddress_IsMismatchWithHint()
    {
        var result = Evaluate([Ip], [], new PublicAddresses(null, null));
        Assert.Equal(DomainDnsStatus.Mismatch, result.Status);
        Assert.Equal(DomainDnsChecker.NoAddressHint, result.Hint);
    }

    [Fact]
    public void Evaluate_Ipv6_ComparesAddresses_NotTheirSpelling()
    {
        var both = new PublicAddresses(Ip, Ip6);
        Assert.Equal(DomainDnsStatus.Ok, Evaluate([Ip], ["2001:DB8:0:0::10"], both).Status);
        Assert.Equal(DomainDnsStatus.Mismatch, Evaluate([Ip], ["2001:db8::11"], both).Status);
        Assert.Equal(DomainDnsStatus.Mismatch, Evaluate([Ip], [Ip6, "2001:db8::11"], both).Status);
        Assert.Equal(DomainDnsStatus.Mismatch, Evaluate([Ip], ["not-an-address"], both).Status);
    }

    [Fact]
    public void Evaluate_Ipv6OnlyHost_NeedsNoARecord_AndRefusesOne()
    {
        var v6Only = new PublicAddresses(null, Ip6);
        Assert.Equal(DomainDnsStatus.Ok, Evaluate([], [Ip6], v6Only).Status);

        var stale = Evaluate([Ip], [Ip6], v6Only);
        Assert.Equal((DomainDnsStatus.Mismatch, DomainDnsChecker.MismatchHint), (stale.Status, stale.Hint));
    }

    [Fact]
    public void Evaluate_OnlyTheAaaaRecordExists_IsMissingTheARecord()
    {
        var result = Evaluate([], [Ip6], new PublicAddresses(Ip, Ip6));
        Assert.Equal((DomainDnsStatus.Missing, DomainDnsChecker.MissingHint), (result.Status, result.Hint));
    }

    [Fact]
    public void Suggest_OnlyDomainsNotOk_AndBindLines()
    {
        var suggester = new DnsRecordSuggester();
        var records = suggester.Suggest(
        [
            (Hostname.Parse("shop.example.com"), DomainDnsStatus.Missing),
            (Hostname.Parse("ok.example.com"), DomainDnsStatus.Ok),
            (Hostname.Parse("cf.example.com"), DomainDnsStatus.Proxied),
            (Hostname.Parse("x-abc123.1-2-3-4.sslip.io"), DomainDnsStatus.NotChecked),
        ], new PublicAddresses(Ip, Ip6));

        Assert.Equal([("A", "shop.example.com", Ip), ("AAAA", "shop.example.com", Ip6)], records.Select(r => (r.Type, r.Name, r.Value)));
        Assert.Equal($"shop.example.com.\t300\tIN\tA\t{Ip}\nshop.example.com.\t300\tIN\tAAAA\t{Ip6}\n", suggester.ToBind(records));
    }

    [Fact]
    public void Sslip_UsesDashedIpv4_AndNeedsOne()
    {
        var factory = new SslipDomainFactory();
        var name = factory.Create("shop", V4Only);
        Assert.NotNull(name);
        Assert.Matches("^shop-[a-z0-9]{6}\\.203-0-113-10\\.sslip\\.io$", name.Value.Value);
        Assert.True(name.Value.IsSslip);
        Assert.Null(factory.Create("shop", new PublicAddresses(null, Ip6)));
    }

    [Fact]
    public void Sslip_LongName_IsCut_WithoutADoubleHyphen_AndNeedsAnIpv4Address()
    {
        var factory = new SslipDomainFactory();
        var name = factory.Create(new string('a', 39) + "-" + new string('b', 20), V4Only);
        Assert.NotNull(name);
        Assert.Matches("^a{39}-[a-z0-9]{6}\\.203-0-113-10\\.sslip\\.io$", name.Value.Value);
        Assert.Null(factory.Create("shop", new PublicAddresses("not-an-address", null)));
        Assert.Null(factory.Create("shop", new PublicAddresses(Ip6, null)));
    }

    [Fact]
    public void Issuer_HttpsOnlyForRealDomains()
    {
        var issuer = new TraefikHttpChallengeIssuer();
        Assert.Equal(DockerProxy.CertResolver, issuer.ResolverFor(true, false));
        Assert.Null(issuer.ResolverFor(true, true));
        Assert.Null(issuer.ResolverFor(false, false));
    }

    private static YamlMappingNode Load(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlMappingNode Node(YamlMappingNode node, params string[] path) =>
        path.Aggregate(node, (n, key) => (YamlMappingNode)n.Children[new YamlScalarNode(key)]);

    private static string Text(YamlMappingNode node, string key) => ((YamlScalarNode)node.Children[new YamlScalarNode(key)]).Value!;

    [Fact]
    public void RenderApp_HttpsDomain_RedirectRouterTlsRouterAndService()
    {
        var yaml = new TraefikRouteRenderer().RenderApp("shop",
            [new ProxyRoute(Hostname.Parse("shop.example.com"), "/", false, ["http://shop-web-1:3000"], DockerProxy.CertResolver, null)]);

        var http = Node(Load(yaml), "http");
        var plain = Node(http, "routers", "shop-0-http");
        Assert.Equal("Host(`shop.example.com`)", Text(plain, "rule"));
        Assert.Equal(DockerProxy.HttpsRedirectMiddleware, ((YamlScalarNode)((YamlSequenceNode)plain.Children[new YamlScalarNode("middlewares")])[0]).Value);
        var secure = Node(http, "routers", "shop-0");
        Assert.Equal(DockerProxy.CertResolver, Text(Node(secure, "tls"), "certResolver"));
        Assert.Equal("shop-0", Text(secure, "service"));
        var servers = (YamlSequenceNode)Node(http, "services", "shop-0", "loadBalancer").Children[new YamlScalarNode("servers")];
        Assert.Equal("http://shop-web-1:3000", Text((YamlMappingNode)servers[0], "url"));
    }

    [Fact]
    public void RenderApp_PathStripRedirectAndHttpOnly()
    {
        var yaml = new TraefikRouteRenderer().RenderApp("shop",
        [
            new ProxyRoute(Hostname.Parse("shop.example.com"), "/api", true, ["http://shop-api-1:8080", "http://shop-api-2:8080"], null, null),
            new ProxyRoute(Hostname.Parse("old.example.com"), "/", false, [], DockerProxy.CertResolver, Hostname.Parse("shop.example.com")),
        ]);

        var http = Node(Load(yaml), "http");
        var api = Node(http, "routers", "shop-0");
        Assert.Equal("Host(`shop.example.com`) && PathPrefix(`/api`)", Text(api, "rule"));
        Assert.False(Node(http, "routers").Children.ContainsKey(new YamlScalarNode("shop-0-http")));
        Assert.Equal("/api", ((YamlScalarNode)((YamlSequenceNode)Node(http, "middlewares", "shop-0-strip", "stripPrefix").Children[new YamlScalarNode("prefixes")])[0]).Value);
        Assert.Equal(2, ((YamlSequenceNode)Node(http, "services", "shop-0", "loadBalancer").Children[new YamlScalarNode("servers")]).Children.Count);
        Assert.Equal("noop@internal", Text(Node(http, "routers", "shop-1"), "service"));
        Assert.Equal("https://shop.example.com${1}", Text(Node(http, "middlewares", "shop-1-redirect", "redirectRegex"), "replacement"));
    }

    [Fact]
    public void RenderApp_Hsts_HeaderMiddlewareOnHttpsRouterOnly()
    {
        var yaml = new TraefikRouteRenderer().RenderApp("shop",
            [new ProxyRoute(Hostname.Parse("shop.example.com"), "/", false, ["http://shop-web-1:3000"], DockerProxy.CertResolver, null, Hsts: true)]);

        var http = Node(Load(yaml), "http");
        Assert.Equal(TraefikRouteRenderer.HstsMaxAgeSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Text(Node(http, "middlewares", "shop-0-hsts", "headers"), "stsSeconds"));
        var secure = (YamlSequenceNode)Node(http, "routers", "shop-0").Children[new YamlScalarNode("middlewares")];
        Assert.Equal(["shop-0-hsts"], secure.Children.Select(c => ((YamlScalarNode)c).Value));
        var plain = (YamlSequenceNode)Node(http, "routers", "shop-0-http").Children[new YamlScalarNode("middlewares")];
        Assert.Equal([DockerProxy.HttpsRedirectMiddleware], plain.Children.Select(c => ((YamlScalarNode)c).Value));
        Assert.DoesNotContain("include", yaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("preload", yaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderApp_HstsWithoutHttps_NoHeader()
    {
        var yaml = new TraefikRouteRenderer().RenderApp("shop",
            [new ProxyRoute(Hostname.Parse("shop.example.com"), "/", false, ["http://shop-web-1:3000"], null, null, Hsts: true)]);

        Assert.DoesNotContain("stsSeconds", yaml);
    }

    [Fact]
    public void RenderShared_HttpsRedirectMiddleware_NoRouters()
    {
        var http = Node(Load(new TraefikRouteRenderer().RenderShared()), "http");
        Assert.Equal("https", Text(Node(http, "middlewares", DockerProxy.HttpsRedirectMiddleware, "redirectScheme"), "scheme"));
        Assert.False(http.Children.ContainsKey(new YamlScalarNode("routers")));
    }
}

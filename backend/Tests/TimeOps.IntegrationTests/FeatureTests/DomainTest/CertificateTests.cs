using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;
using TimeOps.Infra.DomainNames;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DomainTest;

/// <summary>Certificate status (spec 2026-12-06-certificates-design C1): classification, hints and the TLS inspector.</summary>
public sealed class CertificateTests
{
    private const string Host = "app.example.com";
    private const string LeIssuer = "CN=R11, O=Let's Encrypt, C=US";
    private const string StagingIssuer = "CN=(STAGING) Counterfeit Cashew R10, O=(STAGING) Let's Encrypt, C=US";
    private static readonly DateTime Now = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private static TlsPeer Peer(string subject, string issuer, string[] names, DateTime notAfter) =>
        new(subject, issuer, names, notAfter.AddDays(-90), notAfter, true);

    [Fact]
    public void Classify_DefaultCertificate_IsPending()
    {
        var result = CertificateClassifier.Classify(Host, Peer("CN=TRAEFIK DEFAULT CERT", "CN=TRAEFIK DEFAULT CERT", ["x.traefik.default"], Now.AddDays(300)), null, Now);
        Assert.Equal(DomainCertStatus.Pending, result.Status);
    }

    [Fact]
    public void Classify_NameNotCovered_IsPending() =>
        Assert.Equal(DomainCertStatus.Pending, CertificateClassifier.Classify(Host, Peer("CN=other.example.com", LeIssuer, ["other.example.com"], Now.AddDays(60)), null, Now).Status);

    [Fact]
    public void Classify_StagingIssuer_IsStaging()
    {
        var result = CertificateClassifier.Classify(Host, Peer("CN=" + Host, StagingIssuer, [Host], Now.AddDays(60)), null, Now);
        Assert.Equal(DomainCertStatus.Staging, result.Status);
        Assert.Equal(StagingIssuer, result.Issuer);
    }

    [Fact]
    public void Classify_Expired_IsFailed()
    {
        var result = CertificateClassifier.Classify(Host, Peer("CN=" + Host, LeIssuer, [Host], Now.AddDays(-1)), null, Now);
        Assert.Equal(DomainCertStatus.Failed, result.Status);
        Assert.Equal(CertificateClassifier.ExpiredError, result.Error);
    }

    [Fact]
    public void Classify_Valid_IsIssued()
    {
        var notAfter = Now.AddDays(60);
        var result = CertificateClassifier.Classify(Host, Peer("CN=" + Host, LeIssuer, [Host], notAfter), null, Now);
        Assert.Equal(new CertificateObservation(DomainCertStatus.Issued, LeIssuer, notAfter, null, notAfter.AddDays(-90)), result);
    }

    [Fact]
    public void Classify_HandshakeError_IsNotChecked()
    {
        var result = CertificateClassifier.Classify(Host, null, "Connection refused", Now);
        Assert.Equal(DomainCertStatus.NotChecked, result.Status);
        Assert.Equal("Connection refused", result.Error);
    }

    [Fact]
    public void Covers_Wildcard_MatchesOneLabelOnly()
    {
        string[] names = ["*.a.com"];
        Assert.True(CertificateClassifier.Covers(names, "x.a.com"));
        Assert.False(CertificateClassifier.Covers(names, "a.com"));
        Assert.False(CertificateClassifier.Covers(names, "y.x.a.com"));
        Assert.True(CertificateClassifier.Covers(["A.COM"], "a.com"));
    }

    [Fact]
    public void Hints_PickTheCause()
    {
        Assert.Null(CertificateHints.For(DomainCertStatus.Issued, DomainDnsStatus.Ok, null));
        Assert.Equal(CertificateHints.Staging, CertificateHints.For(DomainCertStatus.Staging, DomainDnsStatus.Ok, null));
        Assert.Equal(CertificateHints.Pending, CertificateHints.For(DomainCertStatus.Pending, DomainDnsStatus.Ok, null));
        Assert.Equal(CertificateHints.Dns, CertificateHints.For(DomainCertStatus.Pending, DomainDnsStatus.Missing, null));
        Assert.Equal(CertificateHints.Caa,
            CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Ok, "urn:ietf:params:acme:error:caa: CAA record for example.com prevents issuance"));
        Assert.Equal(CertificateHints.RateLimited,
            CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Ok, "urn:ietf:params:acme:error:rateLimited: too many certificates"));
        Assert.Equal(CertificateHints.Challenge,
            CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Ok, "urn:ietf:params:acme:error:unauthorized: Invalid response 404"));
        Assert.Equal(CertificateHints.Challenge, CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Proxied, null));
        Assert.Equal(CertificateHints.Dns, CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Ok, "DNS problem: NXDOMAIN looking up A"));
        Assert.Equal(CertificateHints.Unknown, CertificateHints.For(DomainCertStatus.Failed, DomainDnsStatus.Ok, "something else"));
    }

    [Fact]
    public void Hints_RenewalOverdue_NamesTheCauseOrTheRenewal()
    {
        Assert.Equal(CertificateHints.RenewalOverdue, CertificateHints.For(DomainCertStatus.Issued, DomainDnsStatus.Ok, null, renewalOverdue: true));
        Assert.Equal(CertificateHints.RenewalOverdue, CertificateHints.For(DomainCertStatus.Staging, DomainDnsStatus.Ok, null, renewalOverdue: true));
        Assert.Equal(CertificateHints.Caa,
            CertificateHints.For(DomainCertStatus.Issued, DomainDnsStatus.Ok, "urn:ietf:params:acme:error:caa: CAA record prevents issuance", renewalOverdue: true));
        Assert.Equal(CertificateHints.Dns, CertificateHints.For(DomainCertStatus.Issued, DomainDnsStatus.Mismatch, null, renewalOverdue: true));
        // Not issued: the overdue flag means nothing.
        Assert.Equal(CertificateHints.Pending, CertificateHints.For(DomainCertStatus.Pending, DomainDnsStatus.Ok, null, renewalOverdue: true));
    }

    [Fact]
    public void RenewBy_NinetyDayCertificate_ThirtyDaysBeforeExpiryPlusGrace()
    {
        var notAfter = Now.AddDays(90);
        Assert.Equal(notAfter.AddDays(-30).AddDays(3), CertificateRenewal.RenewBy(Now, notAfter, TimeSpan.FromDays(3)));
    }

    [Fact]
    public void RenewBy_ShortCertificate_AThirdOfItsLifetimeLeft()
    {
        var notAfter = Now.AddDays(45);
        Assert.Equal(notAfter.AddDays(-15).AddDays(1), CertificateRenewal.RenewBy(Now, notAfter, TimeSpan.FromDays(1)));
    }

    [Fact]
    public void RenewBy_NoLifetime_Null()
    {
        Assert.Null(CertificateRenewal.RenewBy(null, Now, TimeSpan.FromDays(3)));
        Assert.Null(CertificateRenewal.RenewBy(Now, Now, TimeSpan.FromDays(3)));
        Assert.Null(CertificateRenewal.RenewBy(new CertificateObservation(DomainCertStatus.Pending, null, Now.AddDays(90), null, Now), TimeSpan.FromDays(3)));
    }

    [Fact]
    public async Task InspectAsync_ReadsServedCertificate_BySni()
    {
        using var good = SelfSigned(Host, Now.AddDays(30));
        using var other = SelfSigned("other.example.com", Now.AddDays(30));
        await using var server = await TlsServer.StartAsync(name => name == Host ? good : other);

        var (peer, error) = await new TlsInspector().InspectAsync(server.Dial, Host, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Null(error);
        Assert.NotNull(peer);
        Assert.Contains(Host, peer.DnsNames);
        Assert.Equal(good.NotAfter.ToUniversalTime(), peer.NotAfter);
        Assert.False(peer.ChainTrusted);
        Assert.Equal(DomainCertStatus.Issued, CertificateClassifier.Classify(Host, peer, error, Now).Status);
    }

    [Fact]
    public async Task InspectAsync_NoServer_ReturnsError()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        TlsDial dial = async ct =>
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, ct);
            return client.GetStream();
        };

        var (peer, error) = await new TlsInspector().InspectAsync(dial, Host, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Null(peer);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public async Task InspectAsync_SilentServer_TimesOut()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            TlsDial dial = async ct =>
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, ct);
                return client.GetStream();
            };

            var (peer, error) = await new TlsInspector().InspectAsync(dial, Host, TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

            Assert.Null(peer);
            Assert.NotNull(error);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static DockerAppDomain NewDomain(bool https = true)
    {
        var app = new DockerApp(Guid.NewGuid(), Guid.NewGuid(), "shop", "dp1:ciphertext", DockerApp.DefaultTimeoutSeconds, "tester", Now);
        return app.AddDomain(Hostname.Parse(Host), DockerAppDomain.RootPath, false, "web", 80, https, null, false, "tester", Now);
    }

    [Fact]
    public void RecordCert_Pending_SetsPendingSinceOnce()
    {
        var domain = NewDomain();
        domain.RecordCert(DomainCertStatus.Pending, null, null, null, Now);
        domain.RecordCert(DomainCertStatus.Pending, null, null, null, Now.AddMinutes(3));

        Assert.Equal(DomainCertStatus.Pending, domain.CertStatus);
        Assert.Equal(Now, domain.CertPendingSince);
        Assert.Equal(Now.AddMinutes(3), domain.CertCheckedAt);
    }

    [Fact]
    public void RecordCert_Issued_ClearsPendingSince()
    {
        var domain = NewDomain();
        domain.RecordCert(DomainCertStatus.Pending, null, null, null, Now);
        domain.RecordCert(DomainCertStatus.Issued, LeIssuer, Now.AddDays(90), null, Now.AddMinutes(1));

        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.Null(domain.CertPendingSince);
        Assert.Equal(LeIssuer, domain.CertIssuer);
    }

    [Fact]
    public void RecordCert_NotChecked_KeepsTheLastStatus()
    {
        var domain = NewDomain();
        domain.RecordCert(DomainCertStatus.Issued, LeIssuer, Now.AddDays(90), null, Now);
        domain.RecordCert(DomainCertStatus.NotChecked, null, null, "Connection refused", Now.AddHours(1));

        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
        Assert.Equal(LeIssuer, domain.CertIssuer);
        Assert.Equal(Now.AddDays(90), domain.CertNotAfter);
        Assert.Equal("Connection refused", domain.CertError);
        Assert.Equal(Now.AddHours(1), domain.CertCheckedAt);
    }

    [Fact]
    public void RecordCert_RenewBy_KeptForIssuedOnly_AndOverdueAfterIt()
    {
        var domain = NewDomain();
        var renewBy = Now.AddDays(57);
        domain.RecordCert(DomainCertStatus.Issued, LeIssuer, Now.AddDays(90), null, Now, renewBy);

        Assert.Equal(renewBy, domain.CertRenewBy);
        Assert.False(domain.IsRenewalOverdue(renewBy.AddSeconds(-1)));
        Assert.True(domain.IsRenewalOverdue(renewBy));

        domain.RecordCert(DomainCertStatus.NotChecked, null, null, "Connection refused", Now.AddHours(1));
        Assert.Equal(renewBy, domain.CertRenewBy); // an unreachable probe keeps the last certificate

        domain.RecordCert(DomainCertStatus.Pending, null, null, null, Now.AddHours(2), renewBy);
        Assert.Null(domain.CertRenewBy);
        Assert.False(domain.IsRenewalOverdue(renewBy.AddDays(1)));
    }

    [Fact]
    public void RecordRenewalError_OnlyWhenOverdue()
    {
        var domain = NewDomain();
        var renewBy = Now.AddDays(57);
        domain.RecordCert(DomainCertStatus.Issued, LeIssuer, Now.AddDays(90), null, Now, renewBy);

        domain.RecordRenewalError("too early", Now);
        Assert.Null(domain.CertError);

        domain.RecordRenewalError("acme: error renewing", renewBy.AddDays(1));
        Assert.Equal("acme: error renewing", domain.CertError);
        Assert.Equal(DomainCertStatus.Issued, domain.CertStatus);
    }

    [Fact]
    public void RecordCert_HttpsOff_StaysNone()
    {
        var domain = NewDomain(https: false);
        domain.RecordCert(DomainCertStatus.Issued, LeIssuer, Now.AddDays(90), null, Now);

        Assert.Equal(DomainCertStatus.None, domain.CertStatus);
    }

    [Fact]
    public void RecordCert_LongError_Truncated()
    {
        var domain = NewDomain();
        domain.RecordCert(DomainCertStatus.Failed, new string('i', 500), null, new string('e', 5000), Now);

        Assert.Equal(DockerAppDomain.CertErrorMaxLength, domain.CertError!.Length);
        Assert.Equal(DockerAppDomain.CertIssuerMaxLength, domain.CertIssuer!.Length);
    }

    private static X509Certificate2 SelfSigned(string name, DateTime notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(name);
        request.CertificateExtensions.Add(san.Build());
        using var created = request.CreateSelfSigned(notAfter.AddDays(-60), notAfter);
        // Exportable copy so SslStream can use the key on every platform.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null);
    }

    /// <summary>A loopback TLS server choosing its certificate by SNI, answering one handshake per connection.</summary>
    private sealed class TlsServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly Func<string, X509Certificate2> pick;
        private Task? loop;

        private TlsServer(Func<string, X509Certificate2> pick) => this.pick = pick;

        public static Task<TlsServer> StartAsync(Func<string, X509Certificate2> pick)
        {
            var server = new TlsServer(pick);
            server.listener.Start();
            server.loop = server.AcceptAsync();
            return Task.FromResult(server);
        }

        public async Task<Stream> Dial(CancellationToken ct)
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, ct);
            return client.GetStream();
        }

        private async Task AcceptAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(stop.Token); }
                catch (OperationCanceledException) { return; }
                _ = Task.Run(async () =>
                {
                    using (client)
                    await using (var tls = new SslStream(client.GetStream()))
                    {
                        try
                        {
                            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                            {
                                ServerCertificateSelectionCallback = (_, name) => pick(name ?? string.Empty),
                            }, stop.Token);
                        }
                        catch (Exception) { /* the client closes right after the handshake */ }
                    }
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            listener.Stop();
            if (loop is not null) await loop;
            stop.Dispose();
        }
    }
}

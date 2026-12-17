using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text;
using TimeOps.Kubernetes.Charts;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class ChartRepositoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string IndexYaml = """
        apiVersion: v1
        entries:
          web:
            - name: web
              version: 1.9.0
              appVersion: "7"
              urls: [web-1.9.0.tgz]
            - name: web
              version: 1.10.0
              appVersion: "8"
              description: A web app
              deprecated: false
              maintainers: [{ name: team, email: team@example.com }, { email: nameless@example.com }]
              urls: [https://cdn.example.com/web-1.10.0.tgz]
            - name: web
              version: 2.0.0-rc.1
              urls: [web-2.0.0-rc.1.tgz]
          empty: []
          alpha:
            - name: alpha
              version: v0.1.0
              futureField: ignored
        generated: "2026-11-01T00:00:00Z"
        """;

    [Fact]
    public void Index_SortsChartsByName_VersionsNewestFirst_LatestIsStable_SkipsEmptyEntries()
    {
        var charts = ChartIndex.Parse(IndexYaml);

        Assert.Equal(["alpha", "web"], charts.Select(c => c.Name));
        var web = charts[1];
        Assert.Equal(["2.0.0-rc.1", "1.10.0", "1.9.0"], web.Versions.Select(v => v.Version));
        Assert.Equal("1.10.0", web.Latest.Version);
        Assert.True(web.Versions[0].Prerelease);
        Assert.Equal("team", Assert.Single(web.Versions[1].Maintainers).Name);
        Assert.Equal("v0.1.0", charts[0].Latest.Version);
    }

    [Theory]
    [InlineData("not: [valid")]
    [InlineData("apiVersion: v1")]
    public void Index_Invalid_Throws(string yaml) => Assert.Throws<ChartIndexException>(() => ChartIndex.Parse(yaml));

    [Theory]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    [InlineData("1.0.0-rc.2", "1.0.0-rc.10", -1)]
    [InlineData("1.0.0-alpha", "1.0.0-beta", -1)]
    [InlineData("v2.0", "1.9.9", 1)]
    [InlineData("1.0.0+build.1", "1.0.0", 0)]
    [InlineData("latest", "0.0.1", -1)]
    public void Versions_FollowSemVer(string a, string b, int sign) => Assert.Equal(sign, Math.Sign(ChartVersions.Compare(a, b)));

    private static MemoryStream Archive(params (string Path, string Text)[] files)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
            foreach (var (path, text) in files)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
        output.Position = 0;
        return output;
    }

    [Fact]
    public async Task Package_ReadsTheChartsOwnFiles_NotSubcharts_AndCutsLargeOnes()
    {
        var big = new string('x', ChartPackage.MaxFileBytes + 10);
        using var archive = Archive(("web/charts/db/values.yaml", "sub: true"), ("web/Chart.yaml", "name: web"),
            ("web/readme.md", big), ("web/values.yaml", "replicaCount: 1\n"));

        var files = await ChartPackage.ReadAsync(archive, Ct);

        Assert.Equal(("replicaCount: 1\n", false), (files.Values, files.ValuesTruncated));
        Assert.Equal((ChartPackage.MaxFileBytes, true), (files.Readme!.Length, files.ReadmeTruncated));
    }

    [Fact]
    public async Task Package_NotAnArchive_Throws() =>
        await Assert.ThrowsAsync<ChartPackageException>(() => ChartPackage.ReadAsync(new MemoryStream("plain text"u8.ToArray()), Ct));

    [Theory]
    [InlineData("https://charts.example.com", true)]
    [InlineData("http://10.0.0.5:8080/charts/", true)]
    [InlineData("oci://registry.example.com/charts", false)]
    [InlineData("https://user:secret@charts.example.com", false)]
    [InlineData("charts.example.com", false)]
    [InlineData("https://charts.example.com/?token=x", false)]
    [InlineData("", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Urls_OnlyHttpWithoutUserInfo(string url, bool valid) => Assert.Equal(valid, ChartRepositoryUrls.TryParse(url, out _));

    [Fact]
    public void Urls_IndexAndArchives_ResolveAgainstTheRepository()
    {
        Assert.True(ChartRepositoryUrls.TryParse("https://example.com/charts", out var repo));

        Assert.Equal("https://example.com/charts/index.yaml", ChartRepositoryUrls.Index(repo).AbsoluteUri);
        Assert.Equal("https://example.com/charts/web-1.0.0.tgz", ChartRepositoryUrls.Archive(repo, "web-1.0.0.tgz")!.AbsoluteUri);
        Assert.Equal("https://cdn.example.com/w.tgz", ChartRepositoryUrls.Archive(repo, "https://cdn.example.com/w.tgz")!.AbsoluteUri);
        Assert.Null(ChartRepositoryUrls.Archive(repo, "file:///etc/passwd"));
        Assert.Equal("https://example.com/charts", ChartRepositoryUrls.Normalize(new Uri("https://example.com/charts/")));
    }

    /// <summary>Answers by path; records requests (for If-None-Match).</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private static Uri Repo => new("https://charts.example.com/stable");

    [Fact]
    public async Task Reader_Index_ReturnsETag_ThenNotModified()
    {
        var handler = new StubHandler(request =>
        {
            if (request.Headers.IfNoneMatch.Any(t => t.Tag == "\"abc\"")) return new HttpResponseMessage(HttpStatusCode.NotModified);
            var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(IndexYaml) };
            ok.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"abc\"");
            return ok;
        });
        var reader = new HttpChartRepositoryReader(new HttpClient(handler));

        var first = await reader.ReadIndexAsync(Repo, null, Ct);
        var second = await reader.ReadIndexAsync(Repo, first.ETag, Ct);

        Assert.Equal((false, 2, "\"abc\""), (first.NotModified, first.Charts.Count, first.ETag));
        Assert.True(second.NotModified);
        Assert.Equal("https://charts.example.com/stable/index.yaml", handler.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Reader_Failures_AreClassified()
    {
        async Task<ChartRepositoryFailure> Fail(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
            (await Assert.ThrowsAsync<ChartRepositoryException>(() =>
                new HttpChartRepositoryReader(new HttpClient(new StubHandler(answer))).ReadIndexAsync(Repo, null, Ct))).Failure;

        Assert.Equal(ChartRepositoryFailure.NotFound, await Fail(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Equal(ChartRepositoryFailure.Unreachable, await Fail(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)));
        Assert.Equal(ChartRepositoryFailure.Unreachable, await Fail(_ => throw new HttpRequestException("refused")));
        Assert.Equal(ChartRepositoryFailure.Invalid, await Fail(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") }));
        Assert.Equal(ChartRepositoryFailure.TooLarge, await Fail(_ =>
        {
            var big = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            big.Content.Headers.ContentLength = HttpChartRepositoryReader.MaxIndexBytes + 1;
            return big;
        }));
    }

    [Fact]
    public async Task Reader_Files_FromTheArchiveUrl()
    {
        using var archive = Archive(("web/README.md", "# Web"), ("web/values.yaml", "a: 1"));
        var bytes = archive.ToArray();
        var reader = new HttpChartRepositoryReader(new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) })));

        var files = await reader.ReadFilesAsync(new Uri("https://charts.example.com/stable/web-1.0.0.tgz"), Ct);

        Assert.Equal(("# Web", "a: 1"), (files.Readme, files.Values));
    }

    [Theory]
    [InlineData("169.254.169.254", true)]
    [InlineData("fe80::1", true)]
    [InlineData("224.0.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("::ffff:169.254.169.254", true)]
    [InlineData("10.0.0.5", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("140.82.112.3", false)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Reader_BlocksLinkLocalMulticastAndUnspecified_AllowsPrivate(string address, bool blocked) =>
        Assert.Equal(blocked, HttpChartRepositoryReader.IsBlocked(System.Net.IPAddress.Parse(address)));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Package_ManyDecompressedBytes_Throws()
    {
        // A small archive whose content inflates past the cap (zeros compress ~1000:1); no README or values in it.
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            var zeros = new byte[ChartPackage.MaxDecompressedBytes + 1024 * 1024];
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "web/big.bin") { DataStream = new MemoryStream(zeros) });
        }
        output.Position = 0;

        Assert.True(output.Length < HttpChartRepositoryReader.MaxArchiveBytes);
        await Assert.ThrowsAsync<ChartPackageException>(() => ChartPackage.ReadAsync(output, Ct));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Reader_BodyWithoutLength_StopsAtTheCap()
    {
        var reader = new HttpChartRepositoryReader(new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessStream()) })));

        var error = await Assert.ThrowsAsync<ChartRepositoryException>(() =>
            reader.ReadFilesAsync(new Uri("https://charts.example.com/stable/web-1.0.0.tgz"), Ct));

        Assert.Equal(ChartRepositoryFailure.TooLarge, error.Failure);
    }

    /// <summary>Never ends and has no length: only the reader's own cap stops it.</summary>
    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => count;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

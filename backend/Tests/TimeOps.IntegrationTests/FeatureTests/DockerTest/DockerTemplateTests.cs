using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Secrets;
using AuditActions = TimeOps.Domains.Entities.AuditActions;
using AuditCategory = TimeOps.Domains.Entities.AuditCategory;
using AuditEvent = TimeOps.Domains.Entities.AuditEvent;
using TimeOps.IntegrationTests.FeatureTests.SecretStoreTest;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Docker applications from templates (spec 2026-12-04-docker-templates-design).</summary>
public sealed class DockerTemplateTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Postgres = "postgres";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, DockerHostResponse Host, string HostName)> HostAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost("docker");
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host, hostName);
    }

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, Guid hostId, Dictionary<string, string?>? inputs = null,
        Dictionary<string, string?>? secrets = null, IReadOnlyList<Guid>? groups = null, string template = Postgres, string name = "shop") =>
        ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, name, null, null, groups, template, inputs ?? [], secrets),
            TestJson.Options, Ct);

    private static async Task<List<WorkspaceSecretResponse>> SecretsAsync(TestWorkspace ws) =>
        await ApiAssert.Success<List<WorkspaceSecretResponse>>(await ws.Client.GetAsync(SecretRequests.Url(ws), Ct));

    [Fact]
    public async Task ListTemplates_ReturnsPostgresWithItsInputs()
    {
        var (ws, _, _) = await HostAsync();

        var list = await ApiAssert.Success<List<DockerTemplateResponse>>(await ws.Client.GetAsync(ws.Url(DockerTemplateEndpoints.Group), Ct));

        var postgres = Assert.Single(list, t => t.Name == Postgres);
        Assert.Equal(["version", "user", "database", "password", "port"], postgres.Inputs.Select(i => i.Name));
        Assert.Equal(DockerTemplateInputType.Secret, postgres.Inputs.Single(i => i.Name == "password").Type);
        Assert.Equal(("database", "postgresql"), (postgres.Category, postgres.Icon));
    }

    private static string RevealUrl(TestWorkspace ws, Guid id, string input) => $"{AppUrl(ws, id)}/template-values/{input}/reveal";

    private static async Task<string> RevealAsync(TestWorkspace ws, Guid id, string input = "password") =>
        (await ApiAssert.Success<DockerTemplateValueResponse>(await ws.Client.PostAsync(RevealUrl(ws, id, input), null, Ct))).Value;

    private static Task<HttpResponseMessage> PutAsync(TestWorkspace ws, Guid id, Dictionary<string, string?>? secrets, string version = "18-alpine") =>
        ws.Client.PutAsJsonAsync(AppUrl(ws, id), new UpdateDockerAppRequest(null, null, null, Map(("version", version)), secrets), TestJson.Options, Ct);

    private async Task<Guid> ApplyAsync(TestWorkspace ws, Guid appId, Guid? fromRunId = null)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, fromRunId), TestJson.Options, Ct));
        await WaitAsync(ws, run.Id);
        return run.Id;
    }

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, Guid appId)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        var key = appId.ToString();
        return await db.Set<AuditEvent>().AsNoTracking().Where(e => e.WorkspaceId == workspaceId && e.TargetKey == key).ToListAsync(Ct);
    }

    [Fact]
    public async Task Create_EmptyPassword_IsGeneratedAndStoredOnTheApp_NotAsAWorkspaceSecret()
    {
        var (ws, host, hostName) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, new() { ["port"] = "5433" }));

        Assert.Equal(Postgres, app.Template);
        Assert.Equal(1, app.TemplateVersion);
        Assert.Equal("18-alpine", app.Inputs["version"]);
        Assert.Equal("5433", app.Inputs["port"]);
        Assert.Empty(app.TemplateSecrets);
        Assert.Empty(app.SecretRefs);
        Assert.Contains("\"${TIMEOPS_INPUT_PASSWORD}\"", app.Compose);
        Assert.Empty(await SecretsAsync(ws));
        var password = await RevealAsync(ws, app.Id);
        Assert.Matches("^[A-Za-z0-9]{32}$", password);
        Assert.DoesNotContain(password, app.Compose);

        var runId = await ApplyAsync(ws, app.Id);
        Assert.Equal($"TIMEOPS_INPUT_PASSWORD=\"{password}\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName), c => Assert.DoesNotContain(password, c.Script));
        var logs = await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}/logs"), Ct));
        Assert.Contains(logs, l => l.Text.StartsWith("env:", StringComparison.Ordinal) && l.Text.Contains("****", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Text.Contains(password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connection_BeforeApply_HasNoExternalAddress_AfterApply_UsesThePublishedPortAndTheServer()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, new() { ["port"] = "5433", ["database"] = "shop" }));

        Assert.Equal(new DockerConnectionResponse("postgres", "db", "db", 5432, null, null, "shop", "postgres", "password", null,
            "postgres://{user}:{password}@{host}:{port}/{database}"), app.Connection);

        await ApplyAsync(ws, app.Id);

        var applied = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        var db = Assert.Single(applied.Containers);
        Assert.Equal([new DockerPortResponse("0.0.0.0", 5433, 5432, "tcp")], db.Ports);
        Assert.Equal((hostName, (int?)5433), (applied.Connection!.ExternalHost, applied.Connection.ExternalPort));
        var list = await ApiAssert.Success<PagedResponse<DockerAppSummaryResponse>>(await ws.Client.GetAsync(AppsUrl(ws), Ct));
        Assert.Equal(Postgres, Assert.Single(list.Items).Template);
    }

    [Fact]
    public async Task Connection_PortNotPublished_IsInternalOnly_AndNamesAReferencedSecret()
    {
        var (ws, host, _) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASS", "from-the-store-pa55");
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["password"] = "${{ secrets.DB_PASS }}" }));

        await ApplyAsync(ws, app.Id);

        var applied = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.Equal([new DockerPortResponse("", null, 5432, "tcp")], Assert.Single(applied.Containers).Ports);
        Assert.Equal(((string?)null, (int?)null, (string?)null, "DB_PASS"),
            (applied.Connection!.ExternalHost, applied.Connection.ExternalPort, applied.Connection.PasswordInput, applied.Connection.PasswordSecret));
    }

    [Fact]
    public async Task ComposeApp_HasNoConnection_ButItsPorts()
    {
        var (ws, host, _) = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(AppsUrl(ws),
            new CreateDockerAppRequest(host.Id, "web", "services:\n  web:\n    image: nginx:1.27\n    ports: [\"8080:80\"]\n", null), TestJson.Options, Ct));

        await ApplyAsync(ws, app.Id);

        var applied = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.Null(applied.Connection);
        Assert.Equal([new DockerPortResponse("0.0.0.0", 8080, 80, "tcp"), new DockerPortResponse("::", 8080, 80, "tcp")],
            Assert.Single(applied.Containers).Ports);
        var list = await ApiAssert.Success<PagedResponse<DockerAppSummaryResponse>>(await ws.Client.GetAsync(AppsUrl(ws), Ct));
        Assert.Null(Assert.Single(list.Items).Template);
    }

    [Fact]
    public async Task Reveal_IsAudited_WithTheInputName_NeverTheValue()
    {
        var (ws, host, _) = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["password"] = "audit-me-pa55" }));

        await RevealAsync(ws, app.Id);

        var reveal = Assert.Single(await AuditAsync(ws.Id, app.Id));
        Assert.Equal((AuditActions.SecretReveal, AuditCategory.Application, TimeOpsApiFactory.AdminEmail), (reveal.Action, reveal.Category, reveal.ActorName));
        Assert.Contains("password", reveal.Details, StringComparison.Ordinal);
        Assert.DoesNotContain("audit-me-pa55", reveal.Details ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task RepeatedRun_UsesTheStoredValueOfItsSnapshot_NotTheCurrentOne()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["password"] = "first-pa55" }));
        var first = await ApplyAsync(ws, app.Id);
        await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, Map(("password", "second-pa55"))));

        await ApplyAsync(ws, app.Id, fromRunId: first);

        Assert.Equal("TIMEOPS_INPUT_PASSWORD=\"first-pa55\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        await ApplyAsync(ws, app.Id);
        Assert.Equal("TIMEOPS_INPUT_PASSWORD=\"second-pa55\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
    }

    [Fact]
    public async Task Create_TypedPassword_IsStoredOnTheApp_AndRevealed()
    {
        var (ws, host, _) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["password"] = "chosen pa$$ \"x\"" }));

        Assert.Equal("chosen pa$$ \"x\"", await RevealAsync(ws, app.Id));
        Assert.Empty(await SecretsAsync(ws));
    }

    [Theory]
    [InlineData("${{ secrets.DB_PASS }}")]
    [InlineData("${{secrets.DB_PASS}}")]
    [InlineData("  ${{   secrets.DB_PASS   }}  ")]
    public async Task Create_PasswordAsSecretReference_UsesTheWorkspaceSecret(string reference)
    {
        var (ws, host, hostName) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASS", "from-the-store");

        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["password"] = reference }));

        Assert.Equal("DB_PASS", app.TemplateSecrets["password"]);
        Assert.Equal(["DB_PASS"], app.SecretRefs);
        Assert.Contains("\"${{ secrets.DB_PASS }}\"", app.Compose);
        await ApiAssert.Error(await ws.Client.PostAsync(RevealUrl(ws, app.Id, "password"), null, Ct), HttpStatusCode.NotFound,
            DockerAppErrors.Codes.TemplateValueNotFound);

        await ApplyAsync(ws, app.Id);
        Assert.Equal("TIMEOPS_SECRET_DB_PASS=\"from-the-store\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
    }

    [Fact]
    public async Task Create_InvalidInputs_BadOrUnknownReference_UnknownTemplate_AndComposeWithTemplate_AreRefused()
    {
        var (ws, host, _) = await HostAsync();

        var invalid = await ApiAssert.Error(await PostAsync(ws, host.Id, new() { ["user"] = "Bad User", ["version"] = "bad tag", ["nope"] = "x" },
                new() { ["password"] = "${{ secret.db_pass }}" }),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateInputInvalid);
        Assert.Equal(["inputs.nope", "inputs.password", "inputs.user", "inputs.version"], invalid.Details!.Keys.Order());
        await ApiAssert.Error(await PostAsync(ws, host.Id, secrets: new() { ["password"] = "${{ secrets.MISSING }}" }),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.SecretUnknown);
        await ApiAssert.Error(await PostAsync(ws, host.Id, template: "nosuch"), HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateUnknown);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(AppsUrl(ws),
                new CreateDockerAppRequest(host.Id, "shop", "services:\n  a:\n    image: x\n", null, null, Postgres), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        // A digit-leading name is fine: nothing is named after it any more.
        await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, name: "1db"));
    }

    private const string Cloudflared = "cloudflared";

    /// <summary>The shape of a tunnel token: Base64 of the JSON the Cloudflare dashboard shows (never a real one).</summary>
    private const string TunnelToken = "eyJhIjoiMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAiLCJ0IjoiMDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAwIiwicyI6IkFBQUEifQ==";

    [Fact]
    public async Task Create_RequiredSecretEmpty_IsRefused_NeverGenerated()
    {
        var (ws, host, _) = await HostAsync();

        var missing = await ApiAssert.Error(await PostAsync(ws, host.Id, template: Cloudflared), HttpStatusCode.BadRequest,
            DockerAppErrors.Codes.TemplateInputInvalid);
        Assert.Equal(["inputs.token"], missing.Details!.Keys);
        var empty = await ApiAssert.Error(await PostAsync(ws, host.Id, secrets: new() { ["token"] = "" }, template: Cloudflared),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateInputInvalid);
        Assert.Equal(["inputs.token"], empty.Details!.Keys);
    }

    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("not-a-token")]
    [InlineData("eyJ\nTUNNEL_TOKEN=other")] // a second line for the env file
    [InlineData("--url=http://169.254.169.254")]
    public async Task Create_TokenNotShapedLikeATunnelToken_IsRefused(string token)
    {
        var (ws, host, _) = await HostAsync();

        var invalid = await ApiAssert.Error(await PostAsync(ws, host.Id, secrets: new() { ["token"] = token }, template: Cloudflared),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateInputInvalid);
        Assert.Equal(["inputs.token"], invalid.Details!.Keys);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_TypedToken_IsStoredOnTheApp_EmptyOnEditKeepsIt()
    {
        var (ws, host, hostName) = await HostAsync();

        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id, secrets: new() { ["token"] = TunnelToken },
            template: Cloudflared, name: "tunnel"));

        Assert.Contains("TUNNEL_TOKEN: \"${TIMEOPS_INPUT_TOKEN}\"", app.Compose);
        Assert.DoesNotContain(TunnelToken, app.Compose);
        Assert.Equal(TunnelToken, await RevealAsync(ws, app.Id, "token"));
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PutAsJsonAsync(AppUrl(ws, app.Id),
            new UpdateDockerAppRequest(null, null, null, Map(("version", "2026.11.1")), Map(("token", ""))), TestJson.Options, Ct));
        Assert.Equal(TunnelToken, await RevealAsync(ws, app.Id, "token"));

        await ApplyAsync(ws, app.Id);
        Assert.Equal($"TIMEOPS_INPUT_TOKEN=\"{TunnelToken}\"\n", api.Docker.EnvFiles[hostName][app.ComposeProject]);
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName), c => Assert.DoesNotContain(TunnelToken, c.Script));
    }

    [Fact]
    public async Task Create_TokenAsSecretReference_UsesTheWorkspaceSecret()
    {
        var (ws, host, _) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "CLOUDFLARE_TUNNEL_TOKEN");

        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id,
            secrets: new() { ["token"] = "${{ secrets.CLOUDFLARE_TUNNEL_TOKEN }}" }, template: Cloudflared, name: "tunnel"));

        Assert.Equal("CLOUDFLARE_TUNNEL_TOKEN", app.TemplateSecrets["token"]);
        Assert.Contains("TUNNEL_TOKEN: \"${{ secrets.CLOUDFLARE_TUNNEL_TOKEN }}\"", app.Compose);
    }

    [Fact]
    public async Task Update_EmptyKeeps_ValueReplaces_ReferenceSwitches_AndComposeIsRefused()
    {
        var (ws, host, _) = await HostAsync();
        await SecretRequests.CreateAsync(ws, "DB_PASS");
        var app = await ApiAssert.Success<DockerAppResponse>(await PostAsync(ws, host.Id));
        var generated = await RevealAsync(ws, app.Id);

        var updated = await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, Map(("password", "")), "16-alpine"));
        Assert.Contains("postgres:16-alpine", updated.Compose);
        Assert.Equal(generated, await RevealAsync(ws, app.Id));

        await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, Map(("password", "rotated-pa55"))));
        Assert.Equal("rotated-pa55", await RevealAsync(ws, app.Id));

        var referenced = await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, Map(("password", "${{ secrets.DB_PASS }}"))));
        Assert.Equal("DB_PASS", referenced.TemplateSecrets["password"]);
        await ApiAssert.Error(await ws.Client.PostAsync(RevealUrl(ws, app.Id, "password"), null, Ct), HttpStatusCode.NotFound,
            DockerAppErrors.Codes.TemplateValueNotFound);
        var kept = await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, null));
        Assert.Equal("DB_PASS", kept.TemplateSecrets["password"]);

        var back = await ApiAssert.Success<DockerAppResponse>(await PutAsync(ws, app.Id, Map(("password", "typed-again"))));
        Assert.Empty(back.TemplateSecrets);
        Assert.Equal("typed-again", await RevealAsync(ws, app.Id));

        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(AppUrl(ws, app.Id),
                new UpdateDockerAppRequest("services:\n  a:\n    image: x\n", null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateMismatch);
        var plain = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(AppsUrl(ws),
            new CreateDockerAppRequest(host.Id, "plain", "services:\n  a:\n    image: x\n", null), TestJson.Options, Ct));
        await ApiAssert.Error(await PutAsync(ws, plain.Id, null), HttpStatusCode.BadRequest, DockerAppErrors.Codes.TemplateMismatch);
        await ApiAssert.Error(await ws.Client.PostAsync(RevealUrl(ws, plain.Id, "password"), null, Ct), HttpStatusCode.NotFound,
            DockerAppErrors.Codes.TemplateValueNotFound);
    }

    /// <summary>A password with every character a shell, compose, YAML or a config file could misread.</summary>
    private const string HardPassword = "pa$$-\"w o\\rd'`$(x)";

    /// <summary>The template skipped off x86_64 (Microsoft publishes no arm64 image).</summary>
    private const string SqlServerTemplate = "sqlserver";

    /// <summary>
    /// For templates whose secret inputs have a pattern: without ' and \ (the mysql image does not escape them), with upper
    /// case, lower case, digits and symbols (SQL Server's password policy).
    /// </summary>
    private const string PatternPassword = "Pa$$-\"w o`$(x)9";

    /// <summary>
    /// Each built-in template rendered with its defaults on this machine's Docker (opt-in: TIMEOPS_DOCKER_E2E=1): it starts,
    /// becomes healthy with the passwords from the env file, and its client logs in with them.
    /// </summary>
    [Theory]
    [InlineData("postgres", "db", "PGPASSWORD", "psql -h 127.0.0.1 -U postgres -d app -c 'select 1'")]
    [InlineData("mysql", "db", "MYSQL_PWD", "mysql -h 127.0.0.1 -uapp app -e 'select 1'")]
    [InlineData("redis", "redis", "REDISCLI_AUTH", "redis-cli ping | grep -q PONG")]
    [InlineData("mongodb", "mongo", "PASS", "mongosh --quiet -u admin -p \"$PASS\" --authenticationDatabase admin app --eval 'quit(db.runCommand({ ping: 1 }).ok ? 0 : 1)'")]
    [InlineData("mariadb", "db", "MYSQL_PWD", "mariadb -h 127.0.0.1 -uapp app -e 'select 1'")]
    [InlineData("dragonfly", "dragonfly", "REDISCLI_AUTH", "redis-cli ping | grep -q PONG")]
    [InlineData("clickhouse", "clickhouse", "PASS", "clickhouse-client --user app --password \"$PASS\" --database app --query 'select 1'")]
    [InlineData("qdrant", "qdrant", "KEY", "bash -c 'exec 3<>/dev/tcp/127.0.0.1/6333 && printf \"GET /collections HTTP/1.0\\r\\napi-key: %s\\r\\n\\r\\n\" \"$KEY\" >&3 && head -1 <&3 | grep -q \" 200 \"'")]
    [InlineData("chroma", "chroma", "UNUSED", "bash -c 'exec 3<>/dev/tcp/127.0.0.1/8000 && printf \"GET /api/v2/heartbeat HTTP/1.0\\r\\n\\r\\n\" >&3 && head -1 <&3 | grep -q \" 200 \"'")]
    [InlineData("valkey", "valkey", "REDISCLI_AUTH", "valkey-cli ping | grep -q PONG")]
    [InlineData("elasticsearch", "elasticsearch", "PASS", "curl -sf -o /dev/null -u \"elastic:$PASS\" http://127.0.0.1:9200")]
    [InlineData("sqlserver", "mssql", "SQLCMDPASSWORD", "/opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -C -Q 'select 1' -b")]
    [InlineData("rabbitmq", "rabbitmq", "PASS", "rabbitmqctl authenticate_user app \"$PASS\"")]
    [InlineData("meilisearch", "meilisearch", "KEY", "curl -sf -o /dev/null -H \"Authorization: Bearer $KEY\" http://127.0.0.1:7700/keys")]
    [InlineData("prometheus", "prometheus", "UNUSED", "wget -q -O - http://127.0.0.1:9090/api/v1/status/config | grep -q 'job_name: prometheus'")]
    [InlineData("grafana", "grafana", "PASS", "wget -q -O /dev/null --header \"Authorization: Basic $(printf 'admin:%s' \"$PASS\" | base64 | tr -d '\\n')\" http://127.0.0.1:3000/api/user")]
    [InlineData("node-exporter", "node-exporter", "UNUSED", "wget -q -O - http://127.0.0.1:9100/metrics | grep -q '^node_cpu_seconds_total'")]
    public async Task Template_StartsHealthy_AndLogsIn_OnRealDocker(string name, string service, string passwordVariable, string login)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("TIMEOPS_DOCKER_E2E") == "1", "Set TIMEOPS_DOCKER_E2E=1 to run against the local Docker.");
        Assert.SkipWhen(name == SqlServerTemplate && RuntimeInformation.OSArchitecture != Architecture.X64, "The SQL Server image runs on x86_64 only.");
        var dir = Directory.CreateTempSubdirectory($"timeops-{name}-template-").FullName;
        var project = $"timeops-e2e-{name}";
        try
        {
            var template = DockerTemplateCatalog.BuiltIn.Find(name)!;
            var values = template.Inputs.Where(i => i.Type != TemplateInputType.Secret && i.Default is not null).ToDictionary(i => i.Name, i => i.Default!);
            var secretInputs = template.Inputs.Where(i => i.Type == TemplateInputType.Secret).Select(i => i.Name).ToList();
            var password = template.Inputs.Any(i => i.Type == TemplateInputType.Secret && i.Pattern is not null) ? PatternPassword : HardPassword;
            Assert.All(template.Inputs.Where(i => i.Type == TemplateInputType.Secret), i => Assert.Null(DockerTemplateRenderer.Problem(i, password)));
            var compose = DockerTemplateRenderer.Render(template, values, new Dictionary<string, string>(), secretInputs);
            await File.WriteAllTextAsync(Path.Combine(dir, "compose.yaml"), DockerSecrets.HostCompose(compose, []), Ct);
            await File.WriteAllTextAsync(Path.Combine(dir, ".timeops.env"), DockerSecrets.EnvFile(new Dictionary<string, string>(),
                secretInputs.ToDictionary(i => i, _ => password))!, Ct);

            Assert.Equal(0, await DockerAsync(dir, "compose", "--env-file", ".timeops.env", "-p", project, "up", "-d", "--wait", "--wait-timeout", "180"));
            Assert.Equal(0, await DockerAsync(dir, "compose", "--env-file", ".timeops.env", "-p", project, "exec", "-T", "-e",
                $"{passwordVariable}={password}", service, "sh", "-c", login));
        }
        finally
        {
            await DockerAsync(dir, "compose", "--env-file", ".timeops.env", "-p", project, "down", "-v");
            Directory.Delete(dir, recursive: true);
        }
    }

    private static Dictionary<string, string?> Map(params (string Key, string? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static async Task<int> DockerAsync(string dir, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", args) { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await process.StandardOutput.ReadToEndAsync(Ct);
        await process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return process.ExitCode;
    }

    private static async Task WaitAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while ((await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}"), Ct)))
               .Run.Status is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }
}

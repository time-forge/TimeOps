using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>A template's <c>connection:</c> section (strict parsing) and the connection block built from the last container state.</summary>
public sealed class DockerConnectionTests
{
    private const string File = "test.yaml";
    private static readonly TemplateConnection Postgres = DockerTemplateCatalog.BuiltIn.Find("postgres")!.Connection!;
    private static readonly Dictionary<string, string> Inputs = new() { ["user"] = "postgres", ["database"] = "app", ["version"] = "18-alpine" };
    private static readonly Dictionary<string, string> NoSecrets = [];

    private static string Template(string connection) => $$$"""
        apiVersion: timeops/v1
        kind: DockerTemplate
        metadata:
          name: t
          title: T
          description: d
          version: 1
        spec:
          inputs:
            user:
              label: User
              type: text
            password:
              label: Password
              type: secret
              generate: 16
          compose: |
            services:
              db:
                image: "x:1"
                environment:
                  U: "{{ inputs.user }}"
                  P: "{{ inputs.password }}"
          connection:
        {{{connection}}}
        """;

    private static DockerContainerResponse Container(string service, params DockerPortResponse[] ports) =>
        new(service, $"p-{service}-1", "postgres:18-alpine", "running", "", "Up", ports);

    [Fact]
    public void BuiltInPostgres_DescribesItsConnection()
    {
        var postgres = DockerTemplateCatalog.BuiltIn.Find("postgres")!;

        Assert.Equal(("database", "postgresql"), (postgres.Category, postgres.Icon));
        Assert.Equal(new TemplateConnection("postgres", "db", 5432, "user", "database", "password", "postgres://{user}:{password}@{host}:{port}/{database}"),
            postgres.Connection);
    }

    [Theory]
    [InlineData("postgres", "db", 5432, "database", "postgresql")]
    [InlineData("mysql", "db", 3306, "database", "mysql")]
    [InlineData("redis", "redis", 6379, "database", "redis")]
    [InlineData("mongodb", "mongo", 27017, "database", "mongodb")]
    [InlineData("mariadb", "db", 3306, "database", "mariadb")]
    [InlineData("dragonfly", "dragonfly", 6379, "database", "dragonfly")]
    [InlineData("clickhouse", "clickhouse", 9000, "database", "clickhouse")]
    [InlineData("qdrant", "qdrant", 6333, "database", "qdrant")]
    [InlineData("chroma", "chroma", 8000, "database", "chroma")]
    [InlineData("valkey", "valkey", 6379, "database", "valkey")]
    [InlineData("elasticsearch", "elasticsearch", 9200, "database", "elasticsearch")]
    [InlineData("sqlserver", "mssql", 1433, "database", "sqlserver")]
    [InlineData("rabbitmq", "rabbitmq", 5672, "database", "rabbitmq")]
    [InlineData("meilisearch", "meilisearch", 7700, "database", "meilisearch")]
    [InlineData("objectstore", "objectstore", 9000, "database", "objectstore")]
    public void BuiltInTemplates_RenderWithDefaults_AndDescribeAConnection(string name, string service, int port, string category, string icon)
    {
        var template = DockerTemplateCatalog.BuiltIn.Find(name)!;
        var values = template.Inputs.Where(i => i.Type != TemplateInputType.Secret && i.Default is not null).ToDictionary(i => i.Name, i => i.Default!);
        var secrets = template.Inputs.Where(i => i.Type == TemplateInputType.Secret).Select(i => i.Name).ToList();

        var compose = DockerTemplateRenderer.Render(template, values, new Dictionary<string, string>(), secrets);

        Assert.DoesNotContain("{{", compose, StringComparison.Ordinal);
        Assert.All(secrets, s => Assert.Contains($"${{TIMEOPS_INPUT_{s.ToUpperInvariant()}}}", compose, StringComparison.Ordinal));
        Assert.DoesNotContain("ports:", compose, StringComparison.Ordinal); // the optional port input is empty
        Assert.Equal((service, port, category, icon), (template.Connection!.Service, template.Connection.Port, template.Category, template.Icon));
        // The connection names the password whenever the template has one (Chroma has no authentication).
        Assert.Equal(secrets.Count > 0, template.Connection.Password is not null);
        // A generated value must pass the input's own checks (a secret pattern included).
        Assert.All(template.Inputs.Where(i => i.Type == TemplateInputType.Secret),
            i => Assert.Null(DockerTemplateRenderer.Problem(i, DockerTemplateRenderer.Generate(i))));
    }

    /// <summary>
    /// The service on the shared network resolves names through both networks: another application's alias there (an
    /// application name) would win over a private service of the same name (seen: WordPress reaching another app called
    /// <c>mariadb</c>). So every other service of such a template has a name no application can have (e.g. <c>app_db</c>).
    /// </summary>
    [Fact]
    public void BuiltInTemplates_PrivateServicesOfASharedNetworkTemplate_CannotBeAnApplicationName()
    {
        var offenders = DockerTemplateCatalog.BuiltIn.All
            .Where(t => t.SharedNetworkService is not null)
            .SelectMany(t => ComposeOrder.StartOrder(t.Compose)
                .Where(service => service != t.SharedNetworkService && ComposeProject.IsValidName(service))
                .Select(service => $"{t.Name}: {service}"))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("pgadmin", "pgadmin", 80, "postgresql")]
    [InlineData("cloudbeaver", "cloudbeaver", 8978, "cloudbeaver")]
    [InlineData("redisinsight", "redisinsight", 5540, "redisinsight")]
    [InlineData("uptime-kuma", "uptime-kuma", 3001, "uptime-kuma")]
    [InlineData("n8n", "n8n", 5678, "n8n")]
    [InlineData("nocodb", "nocodb", 8080, "nocodb")]
    [InlineData("umami", "umami", 3000, "umami")]
    [InlineData("wordpress", "wordpress", 80, "wordpress")]
    [InlineData("teable", "teable", 3000, "teable")]
    [InlineData("nocobase", "nocobase", 80, "nocobase")]
    [InlineData("grist", "grist", 8484, "grist")]
    [InlineData("appsmith", "appsmith", 80, "appsmith")]
    [InlineData("databasus", "databasus", 4005, "databasus")]
    [InlineData("ntfy", "ntfy", 80, "ntfy")]
    [InlineData("prometheus", "prometheus", 9090, "prometheus")]
    [InlineData("grafana", "grafana", 3000, "grafana")]
    [InlineData("node-exporter", "node-exporter", 9100, "prometheus")]
    [InlineData("loki", "loki", 3100, "loki")]
    [InlineData("alloy", "alloy", 12345, "alloy")]
    [InlineData("gitea", "gitea", 3000, "gitea")]
    [InlineData("keycloak", "keycloak", 8080, "keycloak")]
    [InlineData("phpmyadmin", "phpmyadmin", 80, "phpmyadmin")]
    [InlineData("ghost", "ghost", 2368, "ghost")]
    [InlineData("directus", "directus", 8055, "directus")]
    [InlineData("healthchecks", "healthchecks", 8000, "healthchecks")]
    [InlineData("metabase", "metabase", 3000, "metabase")]
    [InlineData("vaultwarden", "vaultwarden", 80, "vaultwarden")]
    [InlineData("docker-registry", "registry", 5000, "docker-registry")]
    [InlineData("cloudflared", "cloudflared", 2000, "cloudflare")]
    public void BuiltInAppTemplates_RenderWithDefaults_AndDescribeTheirWebInterface(string name, string service, int port, string icon)
    {
        var template = DockerTemplateCatalog.BuiltIn.Find(name)!;
        var values = template.Inputs.Where(i => i.Type != TemplateInputType.Secret && i.Default is not null).ToDictionary(i => i.Name, i => i.Default!);
        var secrets = template.Inputs.Where(i => i.Type == TemplateInputType.Secret).Select(i => i.Name).ToList();

        var compose = DockerTemplateRenderer.Render(template, values, new Dictionary<string, string>(), secrets);

        Assert.DoesNotContain("{{", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("ports:", compose, StringComparison.Ordinal); // the optional port input is empty
        Assert.Null(template.Connection);
        Assert.Equal(new TemplateWeb(service, port), template.Web);
        Assert.Equal(service, template.SharedNetworkService);
        Assert.Equal((TemplateCategories.Application, icon), (template.Category, template.Icon));
        // A required secret is typed by the user (a tunnel token), never generated.
        Assert.All(template.Inputs.Where(i => i.Type == TemplateInputType.Secret && i.Generate is not null),
            i => Assert.Null(DockerTemplateRenderer.Problem(i, DockerTemplateRenderer.Generate(i))));
    }

    [Theory]
    [InlineData("  web:\n    service: nope\n    port: 80", "web.service must be a service")]
    [InlineData("  web:\n    service: db\n    port: 0", "web.port is required")]
    [InlineData("  web:\n    service: db\n    port: 80\n    path: /", "path is not a known key")]
    public void Parse_BadWeb_Throws(string web, string expected)
    {
        var yaml = Template("").Replace("  connection:\n", web + "\n", StringComparison.Ordinal);

        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(yaml, File));
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_WithoutConnection_HasNone()
    {
        var yaml = Template("").Replace("  connection:\n", "", StringComparison.Ordinal);

        Assert.Null(DockerTemplateParser.Parse(yaml, File).Connection);
    }

    [Theory]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432\n    url: \"pg://{host}\"\n    extra: 1", "extra is not a known key")]
    [InlineData("    scheme: PG\n    service: db\n    port: 5432\n    url: \"pg://{host}\"", "scheme must be a URL scheme")]
    [InlineData("    scheme: pg\n    service: web\n    port: 5432\n    url: \"pg://{host}\"", "service must be a service of the compose file")]
    [InlineData("    scheme: pg\n    service: db\n    port: 70000\n    url: \"pg://{host}\"", "port is required")]
    [InlineData("    scheme: pg\n    service: db\n    url: \"pg://{host}\"", "port is required")]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432\n    user: password\n    url: \"pg://{host}\"", "user must name an input that is not a secret")]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432\n    password: user\n    url: \"pg://{host}\"", "password must name a secret input")]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432\n    database: missing\n    url: \"pg://{host}\"", "database must name an input")]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432\n    url: \"pg://{host}/{db}\"", "unknown placeholder {db}")]
    [InlineData("    scheme: pg\n    service: db\n    port: 5432", "url is required")]
    public void Parse_BadConnection_Throws(string connection, string message)
    {
        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(Template(connection), File));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Connection_PublishedOnEveryAddress_IsReachedAtTheServer()
    {
        var containers = new[] { Container("db", new DockerPortResponse("127.0.0.1", 6000, 5432, "tcp"), new DockerPortResponse("::", 5433, 5432, "tcp")) };

        var connection = DockerMappings.Connection(Postgres, "pg", containers, Inputs, NoSecrets, "10.0.0.5");

        Assert.Equal(new DockerConnectionResponse("postgres", "db", "db", 5432, "10.0.0.5", 5433, "app", "postgres", "password", null, Postgres.Url),
            connection);
    }

    [Fact]
    public void Connection_PublishedOnOneAddress_IsReachedAtThatAddress()
    {
        var containers = new[] { Container("db", new DockerPortResponse("127.0.0.1", 6000, 5432, "tcp")) };

        var connection = DockerMappings.Connection(Postgres, "pg", containers, Inputs, NoSecrets, "10.0.0.5");

        Assert.Equal(("127.0.0.1", (int?)6000), (connection.ExternalHost, connection.ExternalPort));
    }

    [Fact]
    public void Connection_NotPublished_OtherServiceOrUdp_HasNoExternalAddress()
    {
        var containers = new[]
        {
            Container("db", new DockerPortResponse("", null, 5432, "tcp"), new DockerPortResponse("0.0.0.0", 5432, 5432, "udp")),
            Container("web", new DockerPortResponse("0.0.0.0", 5432, 5432, "tcp")),
        };

        var connection = DockerMappings.Connection(Postgres, "pg", containers, Inputs, NoSecrets, "10.0.0.5");

        Assert.Equal(((string?)null, (int?)null), (connection.ExternalHost, connection.ExternalPort));
        Assert.Equal(("db", 5432), (connection.InternalHost, connection.InternalPort));
    }

    [Fact]
    public void Connection_ServerGone_HasNoExternalPortEither()
    {
        var containers = new[] { Container("db", new DockerPortResponse("0.0.0.0", 5433, 5432, "tcp")) };

        var connection = DockerMappings.Connection(Postgres, "pg", containers, Inputs, NoSecrets, serverHost: null);

        Assert.Equal(((string?)null, (int?)null), (connection.ExternalHost, connection.ExternalPort));
    }

    [Fact]
    public void Connection_PasswordFromAWorkspaceSecret_NamesTheSecret_NotTheInput()
    {
        var connection = DockerMappings.Connection(Postgres, "pg", [], Inputs, new Dictionary<string, string> { ["password"] = "DB_PASS" }, "10.0.0.5");

        Assert.Equal(((string?)null, "DB_PASS"), (connection.PasswordInput, connection.PasswordSecret));
    }
}

using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using TimeOps.Contracts.Docker;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Template rendering and the secret input rule: <c>${{ secrets.NAME }}</c> = a workspace secret, anything else = a stored value.</summary>
public sealed class DockerTemplateRendererTests
{
    private static readonly DockerTemplate Postgres = DockerTemplateCatalog.BuiltIn.Find("postgres")!;
    private static readonly TemplateInput Password = Postgres.Inputs.Single(i => i.Name == "password");
    private static readonly Dictionary<string, string> Values = new() { ["version"] = "17-alpine", ["user"] = "postgres", ["database"] = "app" };

    [Theory]
    [InlineData("${{ secrets.DB_PASS }}")]
    [InlineData("${{secrets.DB_PASS}}")]
    [InlineData("${{  secrets.DB_PASS  }}")]
    [InlineData("  ${{ secrets.DB_PASS }}  ")]
    [InlineData("${{\tsecrets.DB_PASS\t}}")]
    [InlineData("\n${{ secrets.DB_PASS }}\n")]
    public void ReferencedSecret_WholeValueReference_WithAnySpacing_ReturnsTheName(string value) =>
        Assert.Equal("DB_PASS", DockerTemplateRenderer.ReferencedSecret(value));

    [Theory]
    [InlineData("${{ secrets.A1_B2 }}", "A1_B2")]
    [InlineData("${{ secrets.X }}", "X")]
    public void ReferencedSecret_UpperSnakeCaseNames_AreRecognised(string value, string name) =>
        Assert.Equal(name, DockerTemplateRenderer.ReferencedSecret(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain-pa55")]
    [InlineData("${{ secrets.db_pass }}")]          // names are UPPER_SNAKE_CASE
    [InlineData("${{ secret.DB_PASS }}")]           // `secret.`, not `secrets.`
    [InlineData("${{ DB_PASS }}")]
    [InlineData("${{ secrets.1DB }}")]
    [InlineData("${{ secrets.DB-PASS }}")]
    [InlineData("${ secrets.DB_PASS }")]
    [InlineData("{{ secrets.DB_PASS }}")]
    [InlineData("$${{ secrets.DB_PASS }}")]         // escaped
    [InlineData("${{ secrets.DB_PASS }")]           // unclosed
    [InlineData("x${{ secrets.DB_PASS }}")]         // not the whole value
    [InlineData("${{ secrets.DB_PASS }}x")]
    [InlineData("${{ secrets.A }}${{ secrets.B }}")]
    [InlineData("${{ secrets.DB PASS }}")]
    public void ReferencedSecret_AnythingElse_ReturnsNull(string? value) =>
        Assert.Null(DockerTemplateRenderer.ReferencedSecret(value));

    [Fact]
    public void ReferencedSecret_NameLongerThanASecretName_ReturnsNull()
    {
        Assert.Equal(new string('A', 100), DockerTemplateRenderer.ReferencedSecret($"${{{{ secrets.{new string('A', 100)} }}}}"));
        Assert.Null(DockerTemplateRenderer.ReferencedSecret($"${{{{ secrets.{new string('A', 101)} }}}}"));
    }

    [Theory]
    [InlineData("plain-pa55")]
    [InlineData("with $dollar, \"quotes\" and ${braces}")]
    [InlineData("${{ secrets.DB_PASS }}")]
    [InlineData(" ${{secrets.DB_PASS}} ")]
    public void Problem_SecretInput_ValueOrReference_IsFine(string value) =>
        Assert.Null(DockerTemplateRenderer.Problem(Password, value));

    [Theory]
    [InlineData("${{ secret.DB_PASS }}")]
    [InlineData("${{ secrets.db_pass }}")]
    [InlineData("pre-${{ secrets.DB_PASS }}")]
    [InlineData("${{ secrets.DB_PASS")]
    public void Problem_SecretInput_MalformedReference_IsRefused_NotTakenAsThePassword(string value) =>
        Assert.Contains("${{ secrets.NAME }}", DockerTemplateRenderer.Problem(Password, value));

    [Fact]
    public void Problem_SecretInput_CarriageReturnOrTooLong_IsRefused()
    {
        Assert.NotNull(DockerTemplateRenderer.Problem(Password, "a\rb"));
        Assert.NotNull(DockerTemplateRenderer.Problem(Password, new string('x', DockerTemplateParser.SecretMaxBytes + 1)));
        Assert.Null(DockerTemplateRenderer.Problem(Password, new string('x', DockerTemplateParser.SecretMaxBytes)));
    }

    [Fact]
    public void Render_Limits_AreWrittenUnderEveryService_AsDeployResourcesLimits()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"], new DockerResourceLimits(512, 1250));

        static Dictionary<object, object> At(object node, string key) => (Dictionary<object, object>)((Dictionary<object, object>)node)[key];
        var root = new YamlDotNet.Serialization.Deserializer().Deserialize<Dictionary<object, object>>(compose);
        var limits = At(At(At(At(root, "services"), "db"), "deploy"), "resources");
        Assert.Equal(new Dictionary<object, object> { ["memory"] = "512m", ["cpus"] = "1.25" }, At(limits, "limits"));
    }

    [Fact]
    public void Render_AdvancedLimits_AreWrittenWhereComposeReadsThem()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"],
            new DockerResourceLimits(512, null, 256, 256, 512, "0-1"));

        static Dictionary<object, object> At(object node, string key) => (Dictionary<object, object>)((Dictionary<object, object>)node)[key];
        var db = At(At(new YamlDotNet.Serialization.Deserializer().Deserialize<Dictionary<object, object>>(compose), "services"), "db");
        Assert.Equal(new Dictionary<object, object> { ["memory"] = "256m" }, At(At(At(db, "deploy"), "resources"), "reservations"));
        Assert.Equal("768m", db["memswap_limit"]); // memory + swap: Docker's own field is the total
        Assert.Equal("512", db["cpu_shares"]);
        Assert.Equal("0-1", db["cpuset"]);
        Assert.Contains("cpu_shares: 512\n", compose); // a number, not a string
    }

    [Fact]
    public void Render_UnlimitedSwap_IsMinusOne()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"],
            new DockerResourceLimits(512, null, MemorySwapMib: -1));

        Assert.Contains("memswap_limit: -1\n", compose);
    }

    [Fact]
    public void Render_OneLimitOnly_WritesOnlyThatOne()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"], new DockerResourceLimits(null, 500));

        Assert.Contains("cpus: \"0.5\"", compose);
        Assert.DoesNotContain("memory:", compose);
    }

    [Fact]
    public void Render_NoLimits_WritesNoDeploySection()
    {
        Assert.DoesNotContain("deploy:", DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"]));
        Assert.DoesNotContain("deploy:",
            DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"], new DockerResourceLimits(null, null)));
    }

    [Theory]
    [InlineData(10, "0.01")]
    [InlineData(500, "0.5")]
    [InlineData(1000, "1")]
    [InlineData(1250, "1.25")]
    [InlineData(256000, "256")]
    public void Cores_FromMillicores_UpToTwoDecimals(int millicores, string cores) => Assert.Equal(cores, DockerTemplateRenderer.Cores(millicores));

    private static string SecretTemplate(string secretKeys) => $$$"""
        apiVersion: timeops/v1
        kind: DockerTemplate
        metadata:
          name: t
          title: T
          description: d
          version: 1
          category: application
        spec:
          inputs:
            token:
              label: Token
              type: secret
        {{{secretKeys}}}
          compose: |
            services:
              a:
                image: x
                environment:
                  TOKEN: "{{ inputs.token }}"
        """;

    [Fact]
    public void Parse_RequiredSecretWithoutGenerate_IsTypedByTheUser_NeverGenerated()
    {
        var template = DockerTemplateParser.Parse(SecretTemplate("      required: true"), "t.yaml");

        var token = Assert.Single(template.Inputs);
        Assert.True(token.Required);
        Assert.Null(token.Generate);
    }

    [Fact]
    public void Parse_GeneratedSecret_IsNotRequired()
    {
        var token = Assert.Single(DockerTemplateParser.Parse(SecretTemplate("      generate: 16"), "t.yaml").Inputs);

        Assert.False(token.Required);
        Assert.Equal(16, token.Generate);
    }

    [Theory]
    [InlineData("      required: false", "spec.inputs.token.generate")] // neither generated nor typed
    [InlineData("      required: true\n      generate: 16", "spec.inputs.token.required")] // both
    [InlineData("      required: true\n      default: x", "spec.inputs.token.default")]
    public void Parse_SecretGeneratedAndRequiredTogether_OrNeither_Throws(string keys, string path)
    {
        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(SecretTemplate(keys), "t.yaml"));

        Assert.Contains(path, error.Message, StringComparison.Ordinal);
    }

    private static readonly DockerTemplate Tunnel = DockerTemplateParser.Parse(SecretTemplate("      required: true"), "t.yaml");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MissingRequiredSecrets_EmptyWithNothingKept_IsRequired(string? value)
    {
        var missing = DockerTemplateRenderer.MissingRequiredSecrets(Tunnel, new Dictionary<string, string?> { ["token"] = value }, []);

        Assert.Equal("is required", Assert.Single(missing, p => p.Key == "token").Value);
    }

    [Fact]
    public void MissingRequiredSecrets_GivenOrKept_OrGenerated_IsNotMissing()
    {
        Assert.Empty(DockerTemplateRenderer.MissingRequiredSecrets(Tunnel, new Dictionary<string, string?> { ["token"] = "eyJtyped" }, []));
        // Kept: a reference or a stored value of the application (edit), or unreadable values (reported elsewhere).
        Assert.Empty(DockerTemplateRenderer.MissingRequiredSecrets(Tunnel, new Dictionary<string, string?>(), ["token"]));
        Assert.Empty(DockerTemplateRenderer.MissingRequiredSecrets(Postgres, new Dictionary<string, string?>(), []));
    }

    [Fact]
    public void Generate_RequiredSecret_Throws_NeverDrawsAValue() =>
        Assert.Throws<InvalidOperationException>(() => DockerTemplateRenderer.Generate(Assert.Single(Tunnel.Inputs)));

    [Fact]
    public void Parse_TemplateDeclaringResources_Throws()
    {
        const string yaml = """
            apiVersion: timeops/v1
            kind: DockerTemplate
            metadata:
              name: t
              title: T
              description: d
              version: 1
              category: database
            spec:
              inputs:
                v:
                  label: V
                  type: text
              compose: |
                services:
                  a:
                    image: "x:{{ inputs.v }}"
                    deploy:
                      resources:
                        limits:
                          memory: 1g
            """;

        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(yaml, "t.yaml"));

        Assert.Contains("services.a.deploy.resources", error.Message, StringComparison.Ordinal);
        Assert.Contains("resource limits are set on the application", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_StoredSecret_BecomesAnInputVariable()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"]);

        Assert.Contains("POSTGRES_PASSWORD: \"${TIMEOPS_INPUT_PASSWORD}\"", compose);
        Assert.DoesNotContain("${{", compose);
    }

    [Fact]
    public void Render_ReferencedSecret_BecomesASecretReference()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string> { ["password"] = "DB_PASS" }, []);

        Assert.Contains("POSTGRES_PASSWORD: \"${{ secrets.DB_PASS }}\"", compose);
        Assert.Equal(["DB_PASS"], DockerSecrets.Collect(compose));
    }

    [Fact]
    public void Render_EmptyOptionalInput_DropsItsEntry_AndValuesAreQuoted()
    {
        var withoutPort = DockerTemplateRenderer.Render(Postgres, Values, new Dictionary<string, string>(), ["password"]);
        var withPort = DockerTemplateRenderer.Render(Postgres, new Dictionary<string, string>(Values) { ["port"] = "5433" },
            new Dictionary<string, string>(), ["password"]);

        Assert.DoesNotContain("ports", withoutPort);
        Assert.Contains("\"5433:5432\"", withPort);
        Assert.Contains("\"postgres:17-alpine\"", withPort);
        Assert.Contains("$${POSTGRES_USER}", withPort); // compose's own escape survives
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Render_DollarInATextValue_IsEscaped_SoComposeKeepsItLiteral()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, new Dictionary<string, string>(Values) { ["database"] = "a${HOME}b" },
            new Dictionary<string, string>(), ["password"]);

        Assert.Contains("POSTGRES_DB: \"a$${HOME}b\"", compose);
    }

    private static readonly DockerTemplate TextTemplate = DockerTemplateParser.Parse("""
        apiVersion: timeops/v1
        kind: DockerTemplate
        metadata:
          name: t
          title: T
          description: d
          version: 1
          category: application
        spec:
          inputs:
            note:
              label: Note
              type: text
            other:
              label: Other
              type: text
          compose: |
            services:
              a:
                image: x
                environment:
                  NOTE: "{{ inputs.note }}"
                  OTHER: "{{ inputs.other }}"
        """, "t.yaml");

    /// <summary>
    /// docs/security.md SEC-52: a typed input value lands in a compose string scalar and nowhere else. It cannot add a key,
    /// a service, an anchor or a tag, is never expanded again (another input, a secret reference), and compose reads its
    /// <c>$</c> literally.
    /// </summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("x\"\n    privileged: true")]
    [InlineData("x\n  b:\n    image: evil")]
    [InlineData("x\n    volumes: [\"/:/host\"]")]
    [InlineData("{{ inputs.other }}")]
    [InlineData("${{ secrets.DB_PASSWORD }}")]
    [InlineData("$${{ secrets.DB_PASSWORD }}")]
    [InlineData("${TIMEOPS_SECRET_DB_PASSWORD}")]
    [InlineData("*ref")]
    [InlineData("&a x")]
    [InlineData("!!binary aGk=")]
    [InlineData("<<: *a")]
    [InlineData("'single' \"double\" `tick` # not a comment")]
    public void Render_HostileTextInput_StaysOneLiteralString(string note)
    {
        var compose = DockerTemplateRenderer.Render(TextTemplate, new Dictionary<string, string> { ["note"] = note, ["other"] = "SECRET-OTHER" },
            new Dictionary<string, string>(), []);

        var root = (YamlMappingNode)LoadYaml(compose);
        var services = (YamlMappingNode)root["services"];
        Assert.Equal(["a"], services.Children.Keys.Select(k => ((YamlScalarNode)k).Value));
        var a = (YamlMappingNode)services["a"];
        Assert.Equal(["image", "environment"], a.Children.Keys.Select(k => ((YamlScalarNode)k).Value));
        var environment = (YamlMappingNode)a["environment"];
        Assert.Equal(note.Replace("$", "$$", StringComparison.Ordinal), ((YamlScalarNode)environment["NOTE"]).Value);
        Assert.Equal("SECRET-OTHER", ((YamlScalarNode)environment["OTHER"]).Value);
        Assert.Empty(DockerSecrets.Collect(compose));
        // The host's file keeps it as written: compose reads `$$` as one literal `$`, so no variable is ever read.
        var host = (YamlMappingNode)((YamlMappingNode)((YamlMappingNode)((YamlMappingNode)LoadYaml(DockerSecrets.HostCompose(compose, [])))["services"])["a"])["environment"];
        Assert.Equal(note.Replace("$", "$$", StringComparison.Ordinal), ((YamlScalarNode)host["NOTE"]).Value);
    }

    /// <summary>
    /// docs/security.md SEC-52: a secret's value is written once, into the env file, escaped so compose never reads a
    /// reference or a variable in it (one pass).
    /// </summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("${TIMEOPS_SECRET_B}", "$${TIMEOPS_SECRET_B}")]
    [InlineData("${{ secrets.B }}", "$${{ secrets.B }}")]
    [InlineData("a\"\nTIMEOPS_SECRET_B=\"stolen", "a\\\"\\nTIMEOPS_SECRET_B=\\\"stolen")]
    public void EnvFile_SecretValueWithAReferenceOrALine_IsOneEscapedValue(string value, string written)
    {
        var env = DockerSecrets.EnvFile(new Dictionary<string, string> { ["A"] = value, ["B"] = "b" }, new Dictionary<string, string>())!;

        Assert.Equal($"TIMEOPS_SECRET_A=\"{written}\"\nTIMEOPS_SECRET_B=\"b\"\n", env);
    }

    private static YamlNode LoadYaml(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return stream.Documents[0].RootNode;
    }

    [Fact]
    public void EnvFile_HoldsSecretsAndStoredInputs_UnderTheirOwnPrefixes()
    {
        var env = DockerSecrets.EnvFile(new Dictionary<string, string> { ["DB_PASS"] = "s" }, new Dictionary<string, string> { ["password"] = "p" });

        Assert.Equal("TIMEOPS_INPUT_PASSWORD=\"p\"\nTIMEOPS_SECRET_DB_PASS=\"s\"\n", env);
        Assert.Null(DockerSecrets.EnvFile(new Dictionary<string, string>(), new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("it's", false)]
    [InlineData("back\\slash", false)]
    [InlineData("pa$$-\"w o`$(x)", true)]
    [InlineData("${{ secrets.DB_PASS }}", true)]
    public void SecretPattern_AppliesToTypedValues_NotToReferences(string value, bool valid)
    {
        var mysqlPassword = DockerTemplateCatalog.BuiltIn.Find("mysql")!.Inputs.Single(i => i.Name == "password");

        Assert.Equal(valid, DockerTemplateRenderer.Problem(mysqlPassword, value) is null);
    }

    [Theory]
    [InlineData("18-alpine", true)]
    [InlineData("17.2-alpine", true)]
    [InlineData("19", true)]
    [InlineData("latest", true)]
    [InlineData("bad tag", false)]
    [InlineData("18:alpine", false)]
    [InlineData("-18", false)]
    public void VersionInput_SuggestionsOrAnyImageTag_AreAccepted(string value, bool valid)
    {
        var version = Postgres.Inputs.Single(i => i.Name == "version");

        Assert.Equal(TemplateInputType.Text, version.Type);
        Assert.Contains("18-alpine", version.Options);
        Assert.Equal(valid, DockerTemplateRenderer.Problem(version, value) is null);
    }

    [Theory]
    [InlineData("text", "pattern: \"^[a-z]+$\"", "options: [\"abc\", \"Bad\"]", "inputs.v.options")]
    [InlineData("number", "", "options: [\"1\"]", "is only for select or text")]
    public void Parse_TextOptions_MustFitTheInput_AndNumbersHaveNone(string type, string pattern, string options, string message)
    {
        var yaml = $$$"""
            apiVersion: timeops/v1
            kind: DockerTemplate
            metadata:
              name: t
              title: T
              description: d
              version: 1
            spec:
              inputs:
                v:
                  label: V
                  type: {{{type}}}
                  {{{pattern}}}
                  {{{options}}}
              compose: |
                services:
                  a:
                    image: "x:{{ inputs.v }}"
            """;

        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(yaml, "t.yaml"));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Parse_TextWithOptions_KeepsThemAsSuggestions()
    {
        var yaml = """
            apiVersion: timeops/v1
            kind: DockerTemplate
            metadata:
              name: t
              title: T
              description: d
              version: 1
            spec:
              inputs:
                v:
                  label: V
                  type: text
                  options: ["1", "2"]
                  default: "3"
              compose: |
                services:
                  a:
                    image: "x:{{ inputs.v }}"
            """;

        var input = DockerTemplateParser.Parse(yaml, "t.yaml").Inputs.Single();

        Assert.Equal(["1", "2"], input.Options);
        Assert.Null(DockerTemplateRenderer.Problem(input, "4"));
    }

    [Theory]
    [InlineData("database", true)]
    [InlineData("application", true)]
    [InlineData("system", true)]
    [InlineData("cache", false)]
    [InlineData("databse", false)]
    public void Parse_Category_MustBeAKnownOne(string category, bool valid)
    {
        var yaml = $$$"""
            apiVersion: timeops/v1
            kind: DockerTemplate
            metadata:
              name: t
              title: T
              description: d
              version: 1
              category: {{{category}}}
            spec:
              inputs:
                v:
                  label: V
                  type: text
              compose: |
                services:
                  a:
                    image: "x:{{ inputs.v }}"
            """;

        if (valid)
        {
            Assert.Equal(category, DockerTemplateParser.Parse(yaml, "t.yaml").Category);
            return;
        }
        var error = Assert.Throws<DockerTemplateException>(() => DockerTemplateParser.Parse(yaml, "t.yaml"));
        Assert.Contains("metadata.category", error.Message);
    }

    /// <summary>
    /// A generated value passes its input's pattern every time: SQL Server's policy wants three character kinds, which a
    /// random 32-character draw from letters and digits misses now and then (no digit); <c>Generate</c> draws again.
    /// </summary>
    [Fact]
    public void Generate_WithComplexityPattern_AlwaysPassesIt()
    {
        var password = DockerTemplateCatalog.BuiltIn.Find("sqlserver")!.Inputs.Single(i => i.Name == "password");

        for (var i = 0; i < 1000; i++) Assert.Null(DockerTemplateRenderer.Problem(password, DockerTemplateRenderer.Generate(password)));
        Assert.NotNull(DockerTemplateRenderer.Problem(password, "abcdefghijklmnopQRST")); // two kinds: refused, like SQL Server does
        Assert.Null(DockerTemplateRenderer.Problem(password, "abcdefghijklmnopQRS1"));
    }
}

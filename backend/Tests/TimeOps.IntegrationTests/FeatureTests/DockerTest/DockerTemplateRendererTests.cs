using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Docker.Templates;
using Xunit;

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
    public void Render_DollarInATextValue_IsEscaped_SoComposeKeepsItLiteral()
    {
        var compose = DockerTemplateRenderer.Render(Postgres, new Dictionary<string, string>(Values) { ["database"] = "a${HOME}b" },
            new Dictionary<string, string>(), ["password"]);

        Assert.Contains("POSTGRES_DB: \"a$${HOME}b\"", compose);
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
}

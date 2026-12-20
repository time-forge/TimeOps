using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Secrets;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

/// <summary>
/// A workspace variable inside an existing Secret: the new value lands, and what the chart generated (a password) keeps the
/// cluster's value. A variable is ordinary text, so "the key holds it" must never be a reason to replace the whole key.
/// </summary>
public sealed class VariableMergeTests
{
    private static string? Merge(string rendered, string live, string current, params string[] earlier) =>
        new VariableMerge([new VariableSpelling(current, earlier)], generated: true).Merge(rendered, live, substituted: false);

    [Fact]
    public void GeneratedPassword_UnchangedVariable_KeepsTheLiveText() =>
        Assert.Null(Merge("pg://app:RANDOM-2@db.example.com/app", "pg://app:RANDOM-1@db.example.com/app", "db.example.com", "db.example.com"));

    /// <summary>The first run with the variable: the chart had the same host as text.</summary>
    [Fact]
    public void GeneratedPassword_FirstUse_KeepsTheLiveText() =>
        Assert.Null(Merge("pg://app:RANDOM-2@db.example.com/app", "pg://app:RANDOM-1@db.example.com/app", "db.example.com"));

    [Fact]
    public void GeneratedPassword_ChangedVariable_OnlyTheVariableChanges() =>
        Assert.Equal("pg://app:RANDOM-1@new.example.com/app",
            Merge("pg://app:RANDOM-2@new.example.com/app", "pg://app:RANDOM-1@old.example.com/app", "new.example.com", "old.example.com"));

    [Fact]
    public void WholeValue_Lands_AlsoOnFirstUse() => Assert.Equal("new", Merge("new", "old-literal", "new"));

    /// <summary>Nothing generated in the text: a short value is safe to recognise too.</summary>
    [Theory]
    [InlineData("port=81;x", "port=80;x", "81", "80")]
    [InlineData("a=1;b=12", "a=0;b=02", "1", "0")]
    public void ShortValue_InOtherwiseEqualText_Lands(string rendered, string live, string current, string earlier) =>
        Assert.Equal(rendered, Merge(rendered, live, current, earlier));

    [Fact]
    public void ShortValue_NextToGeneratedText_KeepsTheLiveText() =>
        Assert.Null(Merge("RANDOM-2:81", "RANDOM-1:80", "81", "80"));

    /// <summary>The last apply failed after writing the Secret: the live text holds a value no successful apply recorded.</summary>
    [Fact]
    public void AnyEarlierValue_IsRecognised() =>
        Assert.Equal("pg://RANDOM-1@three.example.com",
            Merge("pg://RANDOM-2@three.example.com", "pg://RANDOM-1@two.example.com", "three.example.com", "one.example.com", "two.example.com"));

    /// <summary>The old value also stands somewhere the chart wrote it as text: which one is the variable is not known.</summary>
    [Fact]
    public void AnotherCopyOfTheOldValue_NextToGeneratedText_KeepsTheLiveText() =>
        Assert.Null(Merge("RANDOM-2 level=debug mode=info", "RANDOM-1 level=info mode=info", "debug", "info"));

    [Fact]
    public void TwoVariablesWithTheSameOldValue_OneChanges_Lands()
    {
        var merge = new VariableMerge([new VariableSpelling("debug", ["info"]), new VariableSpelling("info", ["info"])], generated: true);

        Assert.Equal("a=debug;b=info", merge.Merge("a=debug;b=info", "a=info;b=info", substituted: false));
    }

    [Fact]
    public void TwoVariablesSwapped_Lands()
    {
        var merge = new VariableMerge([new VariableSpelling("host-b", ["host-a"]), new VariableSpelling("host-a", ["host-b"])], generated: true);

        Assert.Equal("host-b host-a", merge.Merge("host-b host-a", "host-a host-b", substituted: false));
    }

    /// <summary>A plain YAML source generates nothing: a value TimeOps wrote there is applied as it is.</summary>
    [Fact]
    public void PlainYaml_SubstitutedKey_IsAppliedAsRendered_OtherKeysAreKept()
    {
        var merge = new VariableMerge([new VariableSpelling("81", [])], generated: false);

        Assert.Equal("port=81;new", merge.Merge("port=81;new", "port=80;old", substituted: true));
        Assert.Null(merge.Merge("port=81;new", "port=80;old", substituted: false));
    }

    /// <summary>Text made of one repeated short value has very many readings: it must end, and quickly.</summary>
    [Fact]
    public void ManyOccurrences_Ends() => Assert.Null(Merge(new string('1', 50_000) + "x", new string('2', 60_000) + "y", "1", "2", "22"));

    [Fact]
    public void Prepare_ChartSecret_KeepsTheGeneratedPassword_AndUpdatesTheHost()
    {
        static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        static string Decode(JsonNode? value) => Encoding.UTF8.GetString(Convert.FromBase64String((string)value!));
        var rendered = JsonNode.Parse("""{"kind":"Secret","stringData":{"password":"RANDOM-2","uri":"pg://app:RANDOM-2@new.example.com"}}""")!.AsObject();
        var live = JsonNode.Parse($$$"""{"data":{"password":"{{{Encode("RANDOM-1")}}}","uri":"{{{Encode("pg://app:RANDOM-1@old.example.com")}}}"}}""")!.AsObject();

        var (body, kept) = SecretPreserver.Prepare(rendered, live, false, null,
            new VariableMerge([new VariableSpelling("new.example.com", ["old.example.com"])], generated: true));

        Assert.Equal("RANDOM-1", Decode(body["data"]!["password"]));
        Assert.Equal("pg://app:RANDOM-1@new.example.com", Decode(body["data"]!["uri"]));
        Assert.Equal(["password"], kept);
    }

    /// <summary>Live bytes that are not text cannot be edited as text.</summary>
    [Fact]
    public void Prepare_BinaryLiveValue_IsKept()
    {
        byte[] bytes = [0xff, 0xfe, .. Encoding.UTF8.GetBytes("old.example.com")];
        var binary = Convert.ToBase64String(bytes);
        var rendered = JsonNode.Parse("""{"stringData":{"k":"RANDOM new.example.com"}}""")!.AsObject();
        var live = JsonNode.Parse($$$"""{"data":{"k":"{{{binary}}}"}}""")!.AsObject();

        var (body, _) = SecretPreserver.Prepare(rendered, live, false, null,
            new VariableMerge([new VariableSpelling("new.example.com", ["old.example.com"])], generated: true));

        Assert.Equal(binary, (string?)body["data"]!["k"]);
    }
}

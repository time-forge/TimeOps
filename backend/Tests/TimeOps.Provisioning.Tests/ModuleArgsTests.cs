using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>Strict reading of a module's arguments: each refusal names the file and the argument's path.</summary>
public sealed class ModuleArgsTests
{
    private const string Source = "test.yaml";
    private const string Path = "spec.steps[0].module.package";

    private static ModuleArgs Args(params (string Name, object? Value)[] values) =>
        new(values.ToDictionary(v => v.Name, v => v.Value), Source, Path);

    private static void Refused(Action read, string argument, string message)
    {
        var error = Assert.Throws<ProfileFormatException>(read);
        Assert.Equal($"{Source}: {Path}.{argument} {message}", error.Message);
    }

    [Fact]
    public void RequiredString_MissingNullOrEmpty_IsRefused()
    {
        Refused(() => Args().RequiredString("name"), "name", "is required");
        Refused(() => Args(("name", null)).RequiredString("name"), "name", "is required");
        Refused(() => Args(("name", "")).RequiredString("name"), "name", "is required");
        Assert.Equal("curl", Args(("name", "curl")).RequiredString("name"));
    }

    [Fact]
    public void OptionalString_AList_IsRefused_ANumber_IsItsText()
    {
        Refused(() => Args(("name", new List<object?> { "a" })).OptionalString("name"), "name", "must be a single value");
        Assert.Equal("8080", Args(("port", 8080)).OptionalString("port"));
        Assert.Null(Args(("name", null)).OptionalString("name"));
    }

    [Fact]
    public void StringOrList_MissingEmptyOrWithABlank_IsRefused()
    {
        Refused(() => Args().StringOrList("names"), "names", "is required");
        Refused(() => Args(("names", new List<object?>())).StringOrList("names"), "names", "must not be empty");
        Refused(() => Args(("names", new List<object?> { "curl", " " })).StringOrList("names"), "names", "must not be empty");
        Refused(() => Args(("names", " ")).StringOrList("names"), "names", "must not be empty");
        Assert.Equal(["curl", "jq"], Args(("names", new List<object?> { "curl", "jq" })).StringOrList("names"));
        Assert.Equal(["curl"], Args(("names", "curl")).StringOrList("names"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    public void Bool_TrueFalseOrFallback(string? value, bool expected) =>
        Assert.Equal(expected, Args(("update", value)).Bool("update", fallback: true));

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    public void Bool_AnythingElse_IsRefused(string value) =>
        Refused(() => Args(("update", value)).Bool("update", fallback: false), "update", "must be true or false");

    [Fact]
    public void OneOf_NotAllowed_IsRefused_MissingIsTheFallback()
    {
        string[] allowed = ["present", "absent"];

        Refused(() => Args(("state", "latest")).OneOf("state", allowed, "present"), "state", "must be one of present, absent");
        Assert.Equal("present", Args().OneOf("state", allowed, "present"));
    }

    [Fact]
    public void RejectUnknown_AnArgumentTheModuleDoesNotHave_IsRefused()
    {
        Refused(() => Args(("name", "curl"), ("color", "red")).RejectUnknown("name", "state"), "color", "is not an argument of this module");
        Args(("name", "curl")).RejectUnknown("name", "state");
    }

    [Fact]
    public void HasAndRaw_ANullValue_IsNotThere()
    {
        var args = Args(("name", null), ("values", new Dictionary<string, object?> { ["a"] = "b" }));

        Assert.False(args.Has("name"));
        Assert.False(args.Has("missing"));
        Assert.True(args.Has("values"));
        Assert.IsType<Dictionary<string, object?>>(args.Raw("values"));
        Assert.Null(args.Raw("missing"));
    }
}

using System.Text.Json;
using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Variables;

/// <summary>The invariants <see cref="WorkspaceVariable"/> keeps by itself, behind the validators.</summary>
public sealed class WorkspaceVariableGuardTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();

    private static WorkspaceVariable New(string value = "https://api.example.com") =>
        new(Workspace, Workspace, "API_URL", " the api ", value, "tester", Now);

    public static TheoryData<string?, bool> Values => new()
    {
        { "x", true },
        { " ", true },
        { "a\tb\nc", true },
        { new string('a', WorkspaceVariable.ValueMaxBytes), true },
        { string.Concat(Enumerable.Repeat("😀", WorkspaceVariable.ValueMaxBytes / 4)), true },
        { null, false },
        { "", false },
        { new string('a', WorkspaceVariable.ValueMaxBytes + 1), false },
        { string.Concat(Enumerable.Repeat("😀", WorkspaceVariable.ValueMaxBytes / 4 + 1)), false },
        { "a\rb", false },
        { "a\0b", false },
        { "a\u001bb", false },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void IsStorable_LimitsBytesAndControlCharacters(string? value, bool expected) =>
        Assert.Equal(expected, WorkspaceVariable.IsStorable(value));

    /// <summary>Not a theory row: the test runner cannot carry an unpaired surrogate.</summary>
    [Fact]
    public void IsStorable_UnpairedSurrogate_IsFalse()
    {
        Assert.False(WorkspaceVariable.IsStorable("a" + (char)0xD800));
        Assert.False(WorkspaceVariable.IsStorable((char)0xDC00 + "a"));
    }

    [Fact]
    public void New_KeepsTheValueAsGiven_TrimsTheDescription()
    {
        var variable = New(" spaced \n");

        Assert.Equal((" spaced \n", "the api"), (variable.Value, variable.Description));
    }

    [Fact]
    public void New_EmptyWorkspaceOrGroup_Throws()
    {
        Assert.Throws<ArgumentException>(() => new WorkspaceVariable(Guid.Empty, Workspace, "A", null, "x", "tester", Now));
        Assert.Throws<ArgumentException>(() => new WorkspaceVariable(Workspace, Guid.Empty, "A", null, "x", "tester", Now));
    }

    [Fact]
    public void New_NameOrDescriptionTooLong_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => new WorkspaceVariable(Workspace, Workspace, "", null, "x", "tester", Now));
        Assert.ThrowsAny<ArgumentException>(() =>
            new WorkspaceVariable(Workspace, Workspace, new string('A', WorkspaceVariable.NameMaxLength + 1), null, "x", "tester", Now));
        Assert.ThrowsAny<ArgumentException>(() =>
            new WorkspaceVariable(Workspace, Workspace, "A", new string('d', WorkspaceVariable.DescriptionMaxLength + 1), "x", "tester", Now));
    }

    [Fact]
    public void SetValue_Unstorable_Throws_KeepsOldValue()
    {
        var variable = New("old");

        Assert.Throws<ArgumentException>(() => variable.SetValue("", "tester", Now));
        Assert.Equal("old", variable.Value);
    }

    /// <summary>A run with the most names and the values that grow the most when written as JSON must still be recorded.</summary>
    [Fact]
    public void RunRecordsVariables_WorstCase_Fits()
    {
        var value = new string('"', WorkspaceVariable.ValueMaxBytes);
        var json = JsonSerializer.Serialize(Enumerable.Range(0, App.MaxSecretNames).ToDictionary(
            i => new string('N', WorkspaceVariable.NameMaxLength - 3) + i.ToString("000"), _ => new { group = Guid.NewGuid(), value }));

        Assert.InRange(json.Length, 1, AppRun.VariableValuesJsonMaxLength);
    }
}

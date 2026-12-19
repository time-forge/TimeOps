using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.SourceRepositories;

/// <summary>The invariants <see cref="SourceRepository"/> keeps by itself, and when its last test goes stale.</summary>
public sealed class SourceRepositoryGuardTests
{
    private const string Actor = "tester";
    private const string Url = "https://git.example.com/shop/web.git";
    private const string Normalized = "https://git.example.com/shop/web";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static SourceRepository New(string name = "web", string? description = null, Guid? credential = null, Guid? workspace = null) =>
        new(workspace ?? Guid.NewGuid(), name, Url, Normalized, description, credential, Actor, Now);

    [Fact]
    public void New_InvalidValues_Throws()
    {
        Assert.Throws<ArgumentException>(() => New(workspace: Guid.Empty));
        Assert.Throws<ArgumentException>(() => New(name: "Web_App"));
        Assert.Throws<ArgumentException>(() => New(credential: Guid.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(description: new string('d', SourceRepository.DescriptionMaxLength + 1)));
        Assert.Throws<ArgumentException>(() => New().MoveLegacyToken(Guid.Empty));
    }

    [Fact]
    public void IsValidName_EmptyOrTooLong_IsFalse()
    {
        Assert.False(SourceRepository.IsValidName(null));
        Assert.False(SourceRepository.IsValidName(""));
        Assert.True(SourceRepository.IsValidName(new string('a', SourceRepository.NameMaxLength)));
        Assert.False(SourceRepository.IsValidName(new string('a', SourceRepository.NameMaxLength + 1)));
    }

    [Fact]
    public void RecordTest_CutsTheMessage_RefusesALongSha()
    {
        var repository = New();

        repository.RecordTest(false, new string('m', SourceRepository.TestMessageMaxLength + 1), null, Now);

        Assert.Equal(SourceRepository.TestMessageMaxLength, repository.LastTestMessage!.Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => repository.RecordTest(true, null, new string('a', SourceRepository.ShaMaxLength + 1), Now));
    }

    [Fact]
    public void Update_SameConnection_KeepsTheLastTest_AnotherCredentialClearsIt()
    {
        var repository = New();
        repository.RecordTest(true, "ok", "abc", Now);

        repository.Update(Url, Normalized, "new text", null, Actor, Now);
        Assert.Equal("abc", repository.LastTestSha);

        repository.Update(Url, Normalized, "new text", Guid.NewGuid(), Actor, Now);
        Assert.Null(repository.LastTestSha);
        Assert.Null(repository.LastTestOk);
    }
}

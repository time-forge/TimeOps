using System.Text;
using TimeOps.Infra.Services.Terminal;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.TerminalTest;

public sealed class Utf8ChunkerTests
{
    [Fact]
    public void Decode_MultibyteSplitAtAnyOffset_IsJoined()
    {
        const string text = "tiếng Việt ─ │ ✓";
        var bytes = Encoding.UTF8.GetBytes(text);

        for (var split = 0; split <= bytes.Length; split++)
        {
            var chunker = new Utf8Chunker();
            var joined = chunker.Decode(bytes.AsSpan(0, split)) + chunker.Decode(bytes.AsSpan(split));
            Assert.Equal(text, joined);
        }
    }
}

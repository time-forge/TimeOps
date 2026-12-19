using System.Text;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Security.Tests;
using Xunit;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Tests;

/// <summary>SEC-57: YAML nested too deep crashes the process (stack overflow), an alias bomb expands without end.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class YamlLimitsTests
{
    [Fact]
    public void Load_FlowNestingAtTheLimit_Loads()
    {
        var stream = YamlLimits.Load(YamlAttacks.FlowNesting(YamlLimits.MaxDepth));

        Assert.IsType<YamlSequenceNode>(stream.Documents[0].RootNode);
    }

    [Fact]
    public void Load_BlockNestingAtTheLimit_Loads()
    {
        var stream = YamlLimits.Load(YamlAttacks.BlockNesting(YamlLimits.MaxDepth));

        Assert.IsType<YamlMappingNode>(stream.Documents[0].RootNode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_NestingAtTheLimit_CanBeWrittenAgain(bool block)
    {
        // Callers change the tree and write it back (Helm values, compose): writing must not have a lower limit than loading.
        var stream = YamlLimits.Load(block ? YamlAttacks.BlockNesting(YamlLimits.MaxDepth) : YamlAttacks.FlowNesting(YamlLimits.MaxDepth));
        using var text = new StringWriter();

        stream.Save(text, assignAnchors: false);

        Assert.Equal(stream.Documents[0].RootNode, YamlLimits.Load(text.ToString()).Documents[0].RootNode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_OneLevelOverTheLimit_IsRefusedWithItsPosition(bool block)
    {
        var yaml = block ? YamlAttacks.BlockNesting(YamlLimits.MaxDepth + 1) : YamlAttacks.FlowNesting(YamlLimits.MaxDepth + 1);

        var error = Assert.Throws<YamlLimitException>(() => YamlLimits.Load(yaml));

        Assert.True(error.Start.Line >= 1);
        Assert.IsAssignableFrom<YamlException>(error);
    }

    [Fact]
    public void Load_NestingThatWouldOverflowTheStack_IsRefused()
    {
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(YamlAttacks.FlowNesting(30_000)));
    }

    [Fact]
    public void Load_AliasBomb_IsRefused()
    {
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(YamlAttacks.AliasBomb(7)));
    }

    [Fact]
    public void Load_AliasesUpToTheLimit_Load()
    {
        // Each alias of a 1 001-node anchor adds 1 000 nodes: 100 of them reach the limit exactly.
        var stream = YamlLimits.Load(AliasesOf(1_000, YamlLimits.MaxAliasNodes / 1_000));

        Assert.IsType<YamlMappingNode>(stream.Documents[0].RootNode);
    }

    [Fact]
    public void Load_OneAliasOverTheLimit_IsRefused()
    {
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(AliasesOf(1_000, YamlLimits.MaxAliasNodes / 1_000 + 1)));
    }

    [Fact]
    public void Load_AnchorsAndMergeKeysOfAComposeFile_Load()
    {
        const string compose = """
            x-common: &common
              restart: unless-stopped
              environment: &env
                TZ: UTC
            services:
              web:
                <<: *common
                image: nginx
              worker:
                <<: *common
                environment: *env
                image: busybox
            """;

        var stream = YamlLimits.Load(compose);

        Assert.Equal(2, ((YamlMappingNode)((YamlMappingNode)stream.Documents[0].RootNode)["services"]).Children.Count);
    }

    [Fact]
    public void Load_AliasNodesOfEveryDocumentAddUp()
    {
        // Each document alone is at the limit: together they are over it.
        var yaml = AliasesOf(1_000, YamlLimits.MaxAliasNodes / 1_000) + "---\n" + AliasesOf(1_000, YamlLimits.MaxAliasNodes / 1_000);

        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(yaml));
    }

    [Theory]
    [InlineData("a: &a [ *a ]\n")]
    [InlineData("a: &a { k: *a }\n")]
    [InlineData("a: &a [ x, [ y, *a ] ]\n")]
    [InlineData("a: &x 1\nb: &x [ *x ]\n")] // the name taken again by the open node
    public void Load_AliasInsideItsOwnAnchor_IsRefused(string yaml)
    {
        // YamlStream links the alias back to the open node: a cycle every walk follows until the stack overflows.
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(yaml));
    }

    [Theory]
    [InlineData("a: *b\nb: &b x\n")]
    [InlineData("a: [ *b ]\nb: &b [ x ]\n")]
    [InlineData("a: &b x\n---\nc: *b\n")] // an anchor of an earlier document
    public void Load_AliasBeforeItsAnchor_IsRefused(string yaml)
    {
        // YamlStream resolves aliases forward, so a bomb written top down is never counted otherwise.
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(yaml));
    }

    [Fact]
    public void Load_AliasBombWrittenTopDown_IsRefused()
    {
        var yaml = new StringBuilder("z:\n");
        for (var i = 7; i >= 1; i--) yaml.Append($"  l{i}: &l{i} [{string.Join(",", Enumerable.Repeat($"*l{i - 1}", 10))}]\n");
        yaml.Append("  l0: &l0 [a,a,a,a,a,a,a,a,a,a]\n");

        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(yaml.ToString()));
    }

    [Fact]
    public void Load_NodesUpToTheLimit_Load()
    {
        // One sequence plus its items.
        var stream = YamlLimits.Load(Items(YamlLimits.MaxNodes - 1));

        Assert.Equal(YamlLimits.MaxNodes - 1, ((YamlSequenceNode)stream.Documents[0].RootNode).Children.Count);
    }

    [Fact]
    public void Load_OneNodeOverTheLimit_IsRefused()
    {
        // A chart prints as much as its loops make: every node costs memory in the tree and in the manifests.
        Assert.Throws<YamlLimitException>(() => YamlLimits.Load(Items(YamlLimits.MaxNodes)));
    }

    private static string Items(int count) => new StringBuilder(count * 2 + 2).Append('[').Append(string.Join(",", Enumerable.Repeat("1", count))).Append("]\n").ToString();

    [Fact]
    public void Load_InvalidYaml_ThrowsTheParserError()
    {
        var error = Assert.ThrowsAny<YamlException>(() => YamlLimits.Load("a: b: c\n"));

        Assert.IsNotType<YamlLimitException>(error);
    }

    private static string AliasesOf(int scalars, int aliases)
    {
        var yaml = new StringBuilder("anchor: &a [").Append(string.Join(",", Enumerable.Repeat("x", scalars))).Append("]\nuses:\n");
        for (var i = 0; i < aliases; i++) yaml.Append("  - *a\n");
        return yaml.ToString();
    }
}

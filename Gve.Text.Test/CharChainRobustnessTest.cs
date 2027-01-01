using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Regression tests for operations which were silently ignored, lost the
/// text, or assigned features to the wrong nodes.
/// </summary>
public sealed class CharChainRobustnessTest
{
    private static ChainOperationContext<char> Run(string text,
        string operations)
    {
        ChainOperationContext<char> context = TestHelper.GetContext(text);
        context.LastTag = "v0";
        Execute(context, operations);
        return context;
    }

    private static void Execute(ChainOperationContext<char> context,
        string operations)
    {
        foreach (CharChainOperation op in
            CharChainOperation.ParseLines(operations))
        {
            op.Id = $"op{context.Steps.Count + 1}";
            op.Execute(context);
        }
    }

    private static string GetText(ChainOperationContext<char> context,
        string? tag = null) => TestHelper.GetVersionString(
            context.Chain.GetTagNodes(tag ?? context.LastTag));

    private static string GetState(ChainOperationContext<char> context) =>
        string.Join("\n", context.Chain.Links) + context.Chain.Nodes.Count +
        context.DumpFeatures() + context.DumpFeatures(true) +
        context.LastTag + context.Steps.Count;

    private static IEnumerable<int> GetNodesWith(
        ChainOperationContext<char> context, string tag, string name,
        string? value = null) =>
        context.GetTagNodeFeatures(tag)
            .Where(p => p.Value.Any(f => f.Name == name &&
                (value == null || f.Value == value)))
            .Select(p => p.Key).Order();

    #region Invalid operations
    [Theory]
    // the target is no more in the version
    [InlineData("2-", "2=X")]
    [InlineData("2-", "2-")]
    [InlineData("2-", "2x2-")]
    [InlineData("2-", "2+]X")]
    [InlineData("2-", "2+[XY")]
    [InlineData("2-", "2>]4")]
    [InlineData("2-", "2<>4")]
    [InlineData("2-", "4>]2")]
    [InlineData("2-", "4x2>[2")]
    [InlineData("2-", "4<>2")]
    // the target is in another branch only
    [InlineData("(v0:v1) 1+[X", "(v0:v2) 6-")]
    // the target never existed, or is the whole text
    [InlineData("2-", "99=X")]
    [InlineData("2-", "0-")]
    [InlineData("2-", "0=X")]
    [InlineData("2-", "0+]X")]
    [InlineData("2-", "1>]0")]
    [InlineData("2-", "1<>0")]
    // the run exceeds the text
    [InlineData("2-", "4x3-")]
    [InlineData("2-", "@2x3=X")]
    [InlineData("2-", "1<>4x3")]
    // moving a text inside itself
    [InlineData("2-", "3>]3")]
    [InlineData("2-", "3>[@1")]
    [InlineData("2-", "3x3>[3")]
    [InlineData("2-", "3x3>]4")]
    [InlineData("2-", "3x3>]5")]
    // swapping overlapping texts
    [InlineData("2-", "3<>3")]
    [InlineData("2-", "3x2<>3x2")]
    [InlineData("2-", "3x2<>4x2")]
    [InlineData("2-", "4x2<>3x2")]
    [InlineData("2-", "1x4<>3x2")]
    // unknown input version
    [InlineData("2-", "(v9:v10) 1-")]
    [InlineData("2-", "(v9:v10) 1:")]
    [InlineData("2-", "(v9:v10) 0:")]
    // existing output version, even when empty
    [InlineData("2-", "(v0:v1) 1-")]
    [InlineData("(v0:v1) 1x5-", "(v0:v1) 1-")]
    [InlineData("(v0:v1) 1x5-", "(v1:v1) 1+]X")]
    public void Execute_Invalid_ThrowsWithoutChanges(string valid,
        string invalid)
    {
        ChainOperationContext<char> context = Run("abcde", valid);
        string state = GetState(context);

        Assert.Throws<InvalidOperationException>(
            () => Execute(context, invalid));

        Assert.Equal(state, GetState(context));
    }
    #endregion

    #region Empty versions
    [Theory]
    [InlineData("a", "1-", "v1")]
    [InlineData("a", "1=\"\"", "v1")]
    [InlineData("a", "(v0:v0) 1-", "v0")]
    [InlineData("abcde", "1x4-\n5-", "v2")]
    [InlineData("abcde", "(v0:v0) 1x4-\n(v0:v0) @0-", "v0")]
    public void Execute_DeletingLastNode_EmptiesVersion(string text,
        string operations, string tag)
    {
        ChainOperationContext<char> context = Run(text, operations);

        Assert.Equal(tag, context.LastTag);
        Assert.Empty(context.Chain.GetTagNodes(tag));
        Assert.Equal(0, context.Chain.GetNodeCount(tag));
        Assert.Equal(0, context.Chain.GetLinkCount(tag));
        Assert.Equal("", context.Steps[^1].Result);
        Assert.Equal([text.Length], context.Steps[^1].RefNodeIds);
    }

    [Fact]
    public void Execute_AfterEmptyVersion_DefaultTagIsNew()
    {
        ChainOperationContext<char> context = Run("abc", "1x3-\n(v0:) 1-");

        Assert.Equal("v2", context.LastTag);
        Assert.Equal("bc", GetText(context));
        Assert.Equal("", GetText(context, "v1"));
    }

    [Fact]
    public void Execute_AnnotateDeletedNodesOfEmptyVersion_Ok()
    {
        ChainOperationContext<char> context = Run("abc",
            "1x3-\n2x2: [note=x]");

        Assert.Equal("", GetText(context));
        Assert.Equal([2, 3], GetNodesWith(context, "v2", "note"));
    }
    #endregion

    #region Features
    [Theory]
    [InlineData("(v0:v0) 5=Y [k=z]", new[] { 7 })]
    [InlineData("(v0:v0) 4x2=YZ [k=z]", new[] { 7, 8 })]
    [InlineData("(v0:v0) 5+]Y [k=z]", new[] { 7 })]
    [InlineData("(v0:v0) 1+[YZ [k=z]", new[] { 7, 8 })]
    [InlineData("(v0:v0) 5=\"\" [k=z]", new int[0])]
    public void Execute_InPlaceTwice_FeaturesOnlyOnAddedNodes(
        string operation, int[] ids)
    {
        // X=6
        ChainOperationContext<char> context = Run("abcde",
            "(v0:v0) 1+[X\n" + operation);

        Assert.Equal(ids, GetNodesWith(context, "v0", "k"));
        Assert.Equal(ids, GetNodesWith(context, "v0",
            OperationMetadata.OPID_KEY, "op2"));
        Assert.Equal(ids, GetNodesWith(context, "v0",
            OperationFeature.F_TRACE_SEG_OUT));
        // the features of the first operation are still there
        Assert.Equal([6], GetNodesWith(context, "v0",
            OperationMetadata.OPID_KEY, "op1"));
    }

    [Theory]
    [InlineData("@0x2<>@3", "dcabef", new[] { 1, 2, 4 })]
    [InlineData("@3<>@0x2", "dcabef", new[] { 1, 2, 4 })]
    [InlineData("@0<>@4x2", "efbcda", new[] { 1, 5, 6 })]
    public void Execute_SwapByIndexInPlace_FeaturesOnSwappedNodes(
        string operation, string text, int[] ids)
    {
        ChainOperationContext<char> context = Run("abcdef",
            $"(v0:v0) {operation} [k=z]");

        Assert.Equal(text, GetText(context));
        Assert.Equal(ids, GetNodesWith(context, "v0", "k"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1x3: [n=1]\n")]
    public void Execute_Delete_AnchorsAddedToNodesWithFeatures(string before)
    {
        ChainOperationContext<char> context = Run("abc", before + "2-");

        Assert.Equal([1], GetNodesWith(context, context.LastTag,
            OperationFeature.F_TRACE_LEFT_ANCHOR));
        Assert.Equal([3], GetNodesWith(context, context.LastTag,
            OperationFeature.F_TRACE_RIGHT_ANCHOR));
    }
    #endregion

    #region Tags
    [Fact]
    public void Execute_TagPrefixOfAnother_FeaturesAreNotMixed()
    {
        ChainOperationContext<char> context = Run("abc",
            "(v0:a_b) 1: [n=1]\n(v0:a) 2: [m=1]\n(a:c) 3: [k=1]\n" +
            "(a:d) 2-");

        Assert.Equal([2, 3], context.GetTagNodeFeatures("c").Keys.Order());
        Assert.Empty(GetNodesWith(context, "c", "n"));
        Assert.Equal([1], context.GetTagNodeFeatures("a_b").Keys);
        Assert.Equal([2], context.GetDeletedNodes("d").Select(n => n.Id));
        Assert.Empty(context.GetDeletedNodes("a"));
        Assert.DoesNotContain("c_b_1", context.NodeFeatures.Keys);
    }

    [Theory]
    [InlineData("x99999999999", "x1")]
    [InlineData("x2147483647", "x1")]
    [InlineData("x2147483646", "x2147483647")]
    [InlineData("x7", "x8")]
    public void Execute_AfterTagWithNumber_DefaultTagIsValid(string tag,
        string expected)
    {
        ChainOperationContext<char> context = Run("abc",
            $"(v0:{tag}) 1-\n2-");

        Assert.Equal(expected, context.LastTag);
        Assert.Equal("c", GetText(context));
    }
    #endregion

    #region Chain
    private static (Chain<char> chain, List<ChainNode<char>> nodes) GetChain()
    {
        Chain<char> chain = new();
        List<ChainNode<char>> nodes = [.. "abcde".Select(
            c => new ChainNode<char>(c))];
        chain.Reset(nodes);
        return (chain, nodes);
    }

    [Fact]
    public void Chain_InvalidRanges_FalseWithoutChanges()
    {
        (Chain<char> chain, List<ChainNode<char>> n) = GetChain();
        chain.DeleteRange("v0", "v1", n[1], n[2]);
        List<string> links = [.. chain.Links.Select(l => l.ToString())];

        foreach (string tag in new[] { "v1", "v2" })
        {
            // reversed
            Assert.False(chain.DeleteRange("v1", tag, n[4], n[3]));
            Assert.False(chain.SwapRanges("v1", tag, n[4], n[3], n[0], n[0]));
            // not in version
            Assert.False(chain.DeleteRange("v1", tag, n[1], n[2]));
            Assert.False(chain.DeleteRange("v1", tag, n[1], n[3]));
            Assert.False(chain.DeleteRange("v1", tag, n[0], n[2]));
            // overlapping
            Assert.False(chain.SwapRanges("v1", tag, n[0], n[3], n[3], n[4]));
            Assert.False(chain.MoveRangeAfter("v1", tag, n[0], n[4], n[3]));
            Assert.False(chain.MoveRangeBefore("v1", tag, n[0], n[4], n[3]));
        }

        Assert.Equal(links, chain.Links.Select(l => l.ToString()));
    }

    [Theory]
    [InlineData("v0")]
    [InlineData("v1")]
    public void Chain_AppendToEmptyVersion_Ok(string newTag)
    {
        (Chain<char> chain, List<ChainNode<char>> n) = GetChain();
        chain.DeleteRange("v0", "v0", n[0], n[4]);

        chain.Append("v0", newTag, new ChainNode<char>('X'));
        chain.AppendRange(newTag, newTag, [new('Y'), new('Z')]);
        Assert.Equal("XYZ", TestHelper.GetVersionString(
            chain.GetTagNodes(newTag)));
        Assert.Equal(4, chain.GetLinkCount(newTag));

        chain.AppendRange("empty", "v2", [new('Y'), new('Z')]);
        Assert.Equal("YZ", TestHelper.GetVersionString(
            chain.GetTagNodes("v2")));
        Assert.Equal(3, chain.GetLinkCount("v2"));
    }

    [Theory]
    [InlineData("v0")]
    [InlineData("v1")]
    public void Chain_InsertEmptyRange_TextUnchanged(string newTag)
    {
        (Chain<char> chain, List<ChainNode<char>> n) = GetChain();

        Assert.True(chain.InsertRangeAfter("v0", newTag, n[1], []));
        Assert.True(chain.InsertRangeBefore("v0", newTag, n[1], []));

        Assert.Equal("abcde", TestHelper.GetVersionString(
            chain.GetTagNodes(newTag)));
        Assert.Equal(6, chain.GetLinkCount(newTag));
    }

    [Fact]
    public void Chain_ResetWithNoNodes_Empty()
    {
        (Chain<char> chain, _) = GetChain();
        chain.Reset([]);
        Assert.Empty(chain.Nodes);
        Assert.Empty(chain.Links);
    }

    [Fact]
    public void Chain_NodesWithIds_NewIdsAreUnique()
    {
        Chain<char> chain = new();
        chain.AppendRange("", "v0", [new('a'), new('b', null, 1),
            new('c', null, 3)]);
        chain.Append("v0", "v0", new ChainNode<char>('d', null, 9));
        chain.Append("v0", "v0", new ChainNode<char>('e'));

        Assert.Equal(5, chain.Nodes.Select(n => n.Id).Distinct().Count());
    }
    #endregion
}

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Regression tests for sequences of operations which produced wrong texts,
/// corrupt versions, or endless loops: mostly at the end of the text.
/// </summary>
public sealed class CharChainRegressionTest
{
    private static ChainOperationContext<char> Run(string text,
        params CharChainOperation[] operations)
    {
        ChainOperationContext<char> context = TestHelper.GetContext(text);
        foreach (CharChainOperation op in operations)
        {
            op.NoTraceFeatures = true;
            op.Execute(context);
        }
        return context;
    }

    private static string GetText(ChainOperationContext<char> context,
        string tag) =>
        TestHelper.GetVersionString(context.Chain.GetTagNodes(tag));

    // a version is well formed when it has a single head and tail link, no
    // duplicate links, and a link more than its nodes
    private static void AssertWellFormed(ChainOperationContext<char> context)
    {
        foreach (string tag in context.Chain.GetDistinctTags())
        {
            List<ChainLink<char>> links = [.. context.Chain.Links
                .Where(l => l.Tag == tag)];
            Assert.Equal(1, links.Count(l => l.IsHead));
            Assert.Equal(1, links.Count(l => l.IsTail));
            Assert.Equal(links.Count, links
                .Select(l => (l.Source?.Id, l.Target?.Id)).Distinct().Count());
            Assert.Equal(context.Chain.GetTagNodes(tag).Count + 1, links.Count);
        }
        // nodes are never duplicated
        Assert.Equal(context.Chain.Nodes.Count,
            context.Chain.Nodes.Distinct().Count());
    }

    // ABCD: A=1 B=2 C=3 D=4; XY appended after D: X=5 Y=6
    private static CharChainAddAfterOperation AppendXY() =>
        new() { At = 4, Run = 1, Value = "XY" };

    #region Append after a replacement or deletion at the end
    [Fact]
    public void AddAfter_AfterRangeReplacementAtEnd_Appends()
    {
        // ABCD => ABXY (X=5 Y=6) => ABXYZ
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainReplaceOperation { At = 3, Run = 2, Value = "XY" },
            new CharChainAddAfterOperation { At = 6, Run = 1, Value = "Z" });

        Assert.Equal("ABXY", GetText(context, "v1"));
        Assert.Equal("ABXYZ", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void AddAfter_AfterExpandingReplacementAtEnd_Appends()
    {
        // ABCD => ABCXY => ABCXYZ
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainReplaceOperation { At = 4, Run = 1, Value = "XY" },
            new CharChainAddAfterOperation { At = 6, Run = 1, Value = "Z" });

        Assert.Equal("ABCXYZ", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void AddAfter_AfterRangeDeletionAtEnd_Appends()
    {
        // ABCD => AB => ABZ
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainDeleteOperation { At = 3, Run = 2 },
            new CharChainAddAfterOperation { At = 2, Run = 1, Value = "Z" });

        Assert.Equal("ABZ", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void MoveAfter_ToLastAfterRangeReplacementAtEnd_Moves()
    {
        // ABCD => ABCXY => BCXYA
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainReplaceOperation { At = 4, Run = 1, Value = "XY" },
            new CharChainMoveAfterOperation { At = 1, Run = 1, To = 6 });

        Assert.Equal("BCXYA", GetText(context, "v2"));
        AssertWellFormed(context);
    }
    #endregion

    #region Edit text appended after the end
    [Fact]
    public void Swap_AppendedLast_Swaps()
    {
        // ABCD => ABCDXY => AYCDXB (this looped forever)
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainSwapOperation { At = 2, Run = 1, To = 6, ToRun = 1 });

        Assert.Equal("AYCDXB", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void Swap_AppendedNotLast_Swaps()
    {
        // ABCD => ABCDXY => AXCDBY
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainSwapOperation { At = 2, Run = 1, To = 5, ToRun = 1 });

        Assert.Equal("AXCDBY", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void MoveBefore_AppendedRange_Moves()
    {
        // ABCD => ABCDXY => AXYBCD
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainMoveBeforeOperation { At = 5, Run = 2, To = 2 });

        Assert.Equal("AXYBCD", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void Delete_AppendedRange_Deletes()
    {
        // ABCD => ABCDXY => ABCD
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainDeleteOperation { At = 5, Run = 2 });

        Assert.Equal("ABCD", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void AddBefore_Appended_Adds()
    {
        // ABCD => ABCDXY => ABCDXQY
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainAddBeforeOperation { At = 6, Run = 1, Value = "Q" });

        Assert.Equal("ABCDXQY", GetText(context, "v2"));
        AssertWellFormed(context);
    }

    [Fact]
    public void Swap_AfterDeletingAppended_Swaps()
    {
        // ABCD => ABCDXY => ABCDX => AXCDB
        ChainOperationContext<char> context = Run("ABCD",
            AppendXY(),
            new CharChainDeleteOperation { At = 6, Run = 1 },
            new CharChainSwapOperation { At = 2, Run = 1, To = 5, ToRun = 1 });

        Assert.Equal("AXCDB", GetText(context, "v3"));
        AssertWellFormed(context);
    }
    #endregion

    #region Moves already in place
    [Fact]
    public void MoveAfter_AlreadyAfter_KeepsText()
    {
        // B is already after A (this deleted B)
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainMoveAfterOperation { At = 2, Run = 1, To = 1 });

        Assert.Equal("ABCD", GetText(context, "v1"));
        AssertWellFormed(context);
    }

    [Fact]
    public void MoveBefore_AlreadyBefore_KeepsText()
    {
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainMoveBeforeOperation { At = 2, Run = 1, To = 3 });

        Assert.Equal("ABCD", GetText(context, "v1"));
        AssertWellFormed(context);
    }

    [Fact]
    public void MoveAfter_Last_DoesNotDuplicateNodes()
    {
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainMoveAfterOperation { At = 1, Run = 1, To = 4 },
            new CharChainMoveBeforeOperation { At = 4, Run = 1, To = 2 });

        Assert.Equal("BCDA", GetText(context, "v1"));
        Assert.Equal("DBCA", GetText(context, "v2"));
        Assert.Equal(4, context.Chain.Nodes.Count);
        AssertWellFormed(context);
    }
    #endregion

    [Fact]
    public void Replace_RangeWithEmpty_Deletes()
    {
        // this threw an index out of range exception
        ChainOperationContext<char> context = Run("ABCDEF",
            new CharChainReplaceOperation { At = 2, Run = 3, Value = "" });

        Assert.Equal("AEF", GetText(context, "v1"));
        AssertWellFormed(context);
    }

    [Fact]
    public void Execute_ExistingOutputTag_Throws()
    {
        // writing into v1 from v0 would merge two texts (and could loop)
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainDeleteOperation { At = 1, Run = 1 });

        CharChainDeleteOperation op = new()
        {
            At = 2,
            Run = 1,
            InputTag = "v0",
            OutputTag = "v1"
        };
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => op.Execute(context));
        Assert.Contains("v1 already exists", ex.Message);
        Assert.Equal("BCD", GetText(context, "v1"));
    }

    [Fact]
    public void Execute_SameInputAndOutputTag_ChangesInPlace()
    {
        ChainOperationContext<char> context = Run("ABCD",
            new CharChainDeleteOperation
            {
                At = 1,
                Run = 1,
                InputTag = "v0",
                OutputTag = "v0"
            });

        Assert.Equal("BCD", GetText(context, "v0"));
        AssertWellFormed(context);
    }
}

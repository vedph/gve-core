using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Tests for the whole operations DSL: sources, full roundtrip, and error
/// locations.
/// </summary>
public sealed class CharChainOperationDslTest
{
    private const string SAMPLE =
        "14×1=\"O\" [immediate=1 *log:=\"uppercase 'old'\"] " +
        "$goethe_1:hand:0:\"A note here\" $riemer";

    private static void AssertSameOperation(CharChainOperation expected,
        CharChainOperation actual)
    {
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.InputTag, actual.InputTag);
        Assert.Equal(expected.OutputTag, actual.OutputTag);
        Assert.Equal(expected.AtAsIndex, actual.AtAsIndex);
        Assert.Equal(expected.At, actual.At);
        Assert.Equal(expected.Run, actual.Run);
        Assert.Equal(expected.Value, actual.Value);
        Assert.Equal(expected.Rank, actual.Rank);
        Assert.Equal(expected.GroupId, actual.GroupId);

        Assert.Equal(expected.Features.Count, actual.Features.Count);
        for (int i = 0; i < expected.Features.Count; i++)
            Assert.Equal(expected.Features[i], actual.Features[i]);

        Assert.Equal(expected.Sources.Count, actual.Sources.Count);
        for (int i = 0; i < expected.Sources.Count; i++)
        {
            OperationSource e = expected.Sources[i];
            OperationSource a = actual.Sources[i];
            Assert.Equal(e.Id, a.Id);
            Assert.Equal(e.Type, a.Type);
            Assert.Equal(e.Rank, a.Rank);
            Assert.Equal(e.Note, a.Note);
        }

        if (expected is IHasToArgument eTo)
        {
            IHasToArgument aTo = (IHasToArgument)actual;
            Assert.Equal(eTo.ToAsIndex, aTo.ToAsIndex);
            Assert.Equal(eTo.To, aTo.To);
        }
        if (expected is CharChainSwapOperation eSwap)
            Assert.Equal(eSwap.ToRun, ((CharChainSwapOperation)actual).ToRun);
    }

    #region Sources
    [Fact]
    public void Parse_Sample_Ok()
    {
        CharChainReplaceOperation op = CharChainOperation
            .Parse<CharChainReplaceOperation>(SAMPLE);

        Assert.Equal(14, op.At);
        Assert.Equal(1, op.Run);
        Assert.Equal("O", op.Value);

        Assert.Equal(2, op.Features.Count);
        Assert.Equal("immediate", op.Features[0].Name);
        Assert.Equal("1", op.Features[0].Value);
        Assert.Equal("log", op.Features[1].Name);
        Assert.Equal("uppercase 'old'", op.Features[1].Value);

        Assert.Equal(2, op.Sources.Count);
        Assert.Equal("goethe_1", op.Sources[0].Id);
        Assert.Equal("hand", op.Sources[0].Type);
        Assert.Equal(0, op.Sources[0].Rank);
        Assert.Equal("A note here", op.Sources[0].Note);
        Assert.Equal("riemer", op.Sources[1].Id);
        Assert.Null(op.Sources[1].Type);
        Assert.Equal(0, op.Sources[1].Rank);
        Assert.Null(op.Sources[1].Note);
    }

    [Fact]
    public void ToString_Sample_Ok()
    {
        CharChainReplaceOperation op = CharChainOperation
            .Parse<CharChainReplaceOperation>(SAMPLE);

        // rank 0 is omitted
        Assert.Equal(
            "14×1=\"O\" [immediate=1 *log:=\"uppercase 'old'\"] " +
            "$goethe_1:hand::\"A note here\" $riemer",
            op.ToString());
    }

    [Fact]
    public void Parse_SourcesWithoutFeatures_Ok()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("1x2-^1@g $a:t:2  $b ");

        Assert.Equal(1, op.Rank);
        Assert.Equal("g", op.GroupId);
        Assert.Empty(op.Features);
        Assert.Equal(2, op.Sources.Count);
        Assert.Equal("a", op.Sources[0].Id);
        Assert.Equal("t", op.Sources[0].Type);
        Assert.Equal(2, op.Sources[0].Rank);
        Assert.Equal("b", op.Sources[1].Id);
    }

    [Fact]
    public void Parse_SourcesAfterToLocator_Ok()
    {
        CharChainMoveAfterOperation op = CharChainOperation
            .Parse<CharChainMoveAfterOperation>("1x2>]@3 $a");

        Assert.True(op.ToAsIndex);
        Assert.Equal(3, op.To);
        Assert.Null(op.GroupId);
        Assert.Single(op.Sources);
        Assert.Equal("a", op.Sources[0].Id);
    }

    [Fact]
    public void Parse_DollarInsideQuotedValue_NotSource()
    {
        CharChainReplaceOperation op = CharChainOperation
            .Parse<CharChainReplaceOperation>("1=\"a $b \\\" $c\"");

        Assert.Equal("a $b \" $c", op.Value);
        Assert.Empty(op.Sources);
    }

    [Fact]
    public void Parse_DollarInsideFeatures_NotSource()
    {
        CharChainAnnotateOperation op = CharChainOperation
            .Parse<CharChainAnnotateOperation>(
                "1x1: [n=\"a $b\" $seg-in=x] $s");

        Assert.Equal(2, op.Features.Count);
        Assert.Equal("a $b", op.Features[0].Value);
        Assert.Equal("$seg-in", op.Features[1].Name);
        Assert.Single(op.Sources);
        Assert.Equal("s", op.Sources[0].Id);
    }

    [Fact]
    public void Parse_UnquotedDollarValue_NotSource()
    {
        CharChainReplaceOperation op = CharChainOperation
            .Parse<CharChainReplaceOperation>("1=$");

        Assert.Equal("$", op.Value);
        Assert.Empty(op.Sources);
    }
    #endregion

    #region Roundtrip
    [Theory]
    [InlineData("1×1=\"X\"")]
    [InlineData("(v0:v1)1×1=\"X\"")]
    [InlineData("(v0:)@1×2=\"X\"")]
    [InlineData("(:v3)1×2=\"\"")]
    [InlineData("1×1=\"X\"^2")]
    [InlineData("1×1-^2")]
    [InlineData("(v0:v1)1×1-^2@g [note=sample] $a")]
    [InlineData("1×0+[\"a b\" [*log:=\"x\"] $a:t:1:n")]
    [InlineData("1×0+]\"a\\\"b\" $\"a b\":\"x:y\"::\"q \\\"z\\\"\"")]
    [InlineData("1×2>[@3^1@grp [g=1]")]
    [InlineData("@1×2>]3 $a $b $c")]
    [InlineData("1×2<>@3×2^2@grp [g=1 !h *v^:=\"x y\"] $a::3")]
    [InlineData("3×2: [note=sample]")]
    [InlineData(SAMPLE)]
    public void RoundTrip_FromText_Ok(string dsl)
    {
        CharChainOperation op = CharChainOperation
            .Parse<CharChainOperation>(dsl);
        string text = op.ToString();
        CharChainOperation op2 = CharChainOperation
            .Parse<CharChainOperation>(text);

        AssertSameOperation(op, op2);
        // the written form is stable
        Assert.Equal(text, op2.ToString());
    }

    [Fact]
    public void RoundTrip_FromObject_Ok()
    {
        CharChainSwapOperation op = new()
        {
            InputTag = "v1",
            OutputTag = "v2",
            AtAsIndex = true,
            At = 3,
            Run = 2,
            ToAsIndex = true,
            To = 8,
            ToRun = 3,
            Rank = 1,
            GroupId = "grp",
            Features =
            [
                new OperationFeature("log", "a \"quoted\" log",
                    FeatureSetPolicy.Single, isGlobal: true),
                new OperationFeature("flag", null, isNegated: true),
            ],
            Sources =
            [
                new OperationSource
                {
                    Id = "goethe",
                    Type = "hand",
                    Rank = 2,
                    Note = "a note: with \"quotes\" and \\ $x"
                },
                new OperationSource { Id = "riemer" },
                new OperationSource { Id = "x:y", Note = "n" },
            ]
        };

        CharChainSwapOperation op2 = CharChainOperation
            .Parse<CharChainSwapOperation>(op.ToString());

        AssertSameOperation(op, op2);
    }

    [Theory]
    [InlineData("1x1=\"X\"")]
    [InlineData("1x1+[\"X\"")]
    [InlineData("1x1+]\"X\"")]
    [InlineData("1x1-")]
    [InlineData("1x1>[3")]
    [InlineData("1x1>]3")]
    [InlineData("1x1<>3")]
    [InlineData("1x1:")]
    public void RoundTrip_AllTypes_WithSources_Ok(string head)
    {
        CharChainOperation op = CharChainOperation
            .Parse<CharChainOperation>(head + " $a:t:1:\"n n\" $b");
        Assert.Equal(2, op.Sources.Count);

        CharChainOperation op2 = CharChainOperation
            .Parse<CharChainOperation>(op.ToString());
        AssertSameOperation(op, op2);
    }
    #endregion

    #region Features
    [Fact]
    public void Parse_NegatedFlagFeatures_Split()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("1x1- [!a !b]");

        Assert.Equal(2, op.Features.Count);
        Assert.True(op.Features.All(f => f.IsNegated));
        Assert.Equal("a", op.Features[0].Name);
        Assert.Equal("b", op.Features[1].Name);
    }
    #endregion

    #region Errors
    [Theory]
    // not an operation at all
    [InlineData("junk", 0)]
    [InlineData("", 0)]
    // source not preceded by space
    [InlineData("1x1-$a", 4)]
    // unexpected body in operation without value
    [InlineData("1x1- junk", 5)]
    [InlineData("1x1- junk [a=1] $s", 5)]
    [InlineData("1x2>]3 junk", 7)]
    // unterminated value
    [InlineData("1=\"a", 2)]
    [InlineData("1=\"a $s", 2)]
    // text after quoted value
    [InlineData("1=\"a\" x", 6)]
    // invalid source rank
    [InlineData("1x1- $a:b:x", 10)]
    // invalid source after valid one
    [InlineData("1x1- $a $:t", 8)]
    // invalid feature
    [InlineData("1x1- [a=1 =b]", 10)]
    // rank overflow
    [InlineData("1x1-^99999", 5)]
    // AT overflow
    [InlineData("99999999999x1-", 0)]
    // invalid TO locator
    [InlineData("1>]x", 3)]
    [InlineData("1<>", 3)]
    public void Parse_Invalid_ThrowsWithPosition(string text, int position)
    {
        OperationParseException ex = Assert.Throws<OperationParseException>(
            () => CharChainOperation.Parse<CharChainOperation>(text));

        Assert.Equal(position, ex.Position);
        Assert.Equal(text, ex.Text);
        Assert.Contains($"column {position + 1}", ex.Message);
    }

    [Fact]
    public void Parse_InvalidSourceRank_ReportsSpan()
    {
        OperationParseException ex = Assert.Throws<OperationParseException>(
            () => CharChainOperation.Parse<CharChainOperation>(
                "1x1- [a=1] $a:b:xyz:n"));

        Assert.Equal(16, ex.Position);
        Assert.Equal(3, ex.Length);
        Assert.Contains("rank", ex.Reason);
    }

    [Fact]
    public void ParseLines_Ok()
    {
        IList<CharChainOperation> ops = CharChainOperation.ParseLines(
            "1x1=\"X\" $a\r\n\r\n   \n2x1- $b:t\n");

        Assert.Equal(2, ops.Count);
        Assert.Equal("a", ops[0].Sources[0].Id);
        Assert.Equal("b", ops[1].Sources[0].Id);
    }

    [Fact]
    public void ParseLines_Invalid_ReportsLine()
    {
        OperationParseException ex = Assert.Throws<OperationParseException>(
            () => CharChainOperation.ParseLines(
                "1x1=\"X\"\r\n\r\n1x1- $:t\r\n"));

        Assert.Equal(3, ex.Line);
        Assert.Equal(5, ex.Position);
        Assert.Equal("1x1- $:t", ex.Text);
        Assert.Equal("Missing source ID at line 3, column 6: 1x1- $:t",
            ex.Message);
    }

    [Fact]
    public void TryParse_Invalid_False()
    {
        Assert.False(CharChainOperation.TryParse(
            "1x1- $a:b:x", out CharChainOperation? op));
        Assert.Null(op);
    }
    #endregion
}

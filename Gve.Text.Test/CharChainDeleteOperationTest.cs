using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

public sealed class CharChainDeleteOperationTest
{
    #region Parsing
    [Fact]
    public void ParseOperation_At1Run1()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("1x1-");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Null(op.InputTag);
        Assert.Null(op.OutputTag);
        Assert.False(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(1, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(0, op.Rank);
        Assert.Null(op.GroupId);
        Assert.Empty(op.Features);
    }

    [Fact]
    public void ParseOperation_AtIndex1Run2()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("@1x2-");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Null(op.InputTag);
        Assert.Null(op.OutputTag);
        Assert.True(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(2, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(0, op.Rank);
        Assert.Null(op.GroupId);
        Assert.Empty(op.Features);
    }

    [Fact]
    public void ParseOperation_VerAt1Run1()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("(v0:v1)1x1-");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Equal("v0", op.InputTag);
        Assert.Equal("v1", op.OutputTag);
        Assert.False(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(1, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(0, op.Rank);
        Assert.Null(op.GroupId);
        Assert.Empty(op.Features);
    }

    [Fact]
    public void ParseOperation_VerAt1Run1Rank()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("(v0:v1)1x1-^2");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Equal("v0", op.InputTag);
        Assert.Equal("v1", op.OutputTag);
        Assert.False(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(1, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(2, op.Rank);
        Assert.Null(op.GroupId);
        Assert.Empty(op.Features);
    }

    [Fact]
    public void ParseOperation_VerAt1Run1Group()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("(v0:v1)1x1-@g1");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Equal("v0", op.InputTag);
        Assert.Equal("v1", op.OutputTag);
        Assert.False(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(1, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(0, op.Rank);
        Assert.Equal("g1", op.GroupId);
        Assert.Empty(op.Features);
    }

    [Fact]
    public void ParseOperation_VerAt1Run1Meta()
    {
        CharChainDeleteOperation op = CharChainOperation
            .Parse<CharChainDeleteOperation>("(v0:v1)1x1- [note=sample]");

        Assert.Equal(OperationType.Delete, op.Type);
        Assert.Equal("v0", op.InputTag);
        Assert.Equal("v1", op.OutputTag);
        Assert.False(op.AtAsIndex);
        Assert.Equal(1, op.At);
        Assert.Equal(1, op.Run);
        Assert.Null(op.Value);

        Assert.Equal(0, op.Rank);
        Assert.Null(op.GroupId);
        Assert.Single(op.Features);
        Assert.Equal("note", op.Features[0].Name);
        Assert.Equal("sample", op.Features[0].Value);
        Assert.Equal(FeatureSetPolicy.Multiple, op.Features[0].SetPolicy);
    }
    #endregion

    [Fact]
    public void Execute_DeleteSingle()
    {
        ChainOperationContext<char> context = new();
        context.Chain.AppendRange("", "v0", TestHelper.GetNodesFrom("ABC"));
        CharChainDeleteOperation op = new()
        {
            At = 1,
            Run = 1,
            InputTag = "v0",
            OutputTag = "v1",
            Features =
            [
                OperationFeature.Parse("*log:=\"deleted A from ABC\""),
                new OperationFeature("reason", "don't like A")
            ],
            NoTraceFeatures = true
        };

        op.Execute(context);

        Assert.Equal("BC", TestHelper.GetVersionString(
            context.Chain.GetTagNodes("v1")));
        // context tag
        Assert.Equal("v1", context.LastTag);
        // context features
        Assert.Single(context.Features);
        Assert.Equal("log", context.Features[0].Name);
        Assert.Equal("deleted A from ABC", context.Features[0].Value);
        // node features
        List<OperationFeature> features = context.NodeFeatures["v1_1"];
        Assert.NotEmpty(features);
        Assert.Equal("reason", features[0].Name);
        Assert.Equal("don't like A", features[0].Value);
        // context steps
        Assert.Single(context.Steps);
        Assert.Equal("v0", context.Steps[0].InputTag);
        Assert.Equal("v1", context.Steps[0].OutputTag);
        Assert.Same(op, context.Steps[0].Operation);
    }

    [Fact]
    public void Execute_DeleteRange()
    {
        ChainOperationContext<char> context = new();
        context.Chain.AppendRange("", "v0", TestHelper.GetNodesFrom("ABC"));
        CharChainDeleteOperation op = new()
        {
            At = 2,
            Run = 2,
            InputTag = "v0",
            OutputTag = "v1",
            Features =
            [
                OperationFeature.Parse("*log:=\"deleted BC from ABC\""),
                new OperationFeature("reason", "don't like BC")
            ],
            NoTraceFeatures = true
        };

        op.Execute(context);

        Assert.Equal("A", TestHelper.GetVersionString(
            context.Chain.GetTagNodes("v1")));
        // context tag
        Assert.Equal("v1", context.LastTag);
        // context features
        Assert.Single(context.Features);
        Assert.Equal("log", context.Features[0].Name);
        Assert.Equal("deleted BC from ABC", context.Features[0].Value);
        // node features
        List<OperationFeature> features = context.NodeFeatures["v1_2"];
        Assert.NotEmpty(features);
        Assert.Equal("reason", features[0].Name);
        Assert.Equal("don't like BC", features[0].Value);

        features = context.NodeFeatures["v1_3"];
        Assert.NotEmpty(features);
        Assert.Equal("reason", features[0].Name);
        Assert.Equal("don't like BC", features[0].Value);

        // context steps
        Assert.Single(context.Steps);
        Assert.Equal("v0", context.Steps[0].InputTag);
        Assert.Equal("v1", context.Steps[0].OutputTag);
        Assert.Same(op, context.Steps[0].Operation);
    }

    [Fact]
    public void Execute_DeleteRange_TraceFeatures()
    {
        // delete BC from ABC
        ChainOperationContext<char> context = new();
        context.Chain.AppendRange("", "v0", TestHelper.GetNodesFrom("ABC"));
        CharChainDeleteOperation op = new()
        {
            At = 2,
            Run = 2,
            InputTag = "v0",
            OutputTag = "v1",
            Features =
            [
                OperationFeature.Parse("*log:=\"deleted BC from ABC\""),
                new OperationFeature("reason", "don't like BC")
            ],
        };

        op.Execute(context);

        Assert.Equal("A", TestHelper.GetVersionString(
            context.Chain.GetTagNodes("v1")));
        // context tag
        Assert.Equal("v1", context.LastTag);
        // context features
        Assert.Single(context.Features);
        Assert.Equal("log", context.Features[0].Name);
        Assert.Equal("deleted BC from ABC", context.Features[0].Value);

        // node features
        Assert.Equal(5, context.NodeFeatures.Count);

        // input nodes:
        // v0_2
        List<OperationFeature> features = context.NodeFeatures["v0_2"];
        Assert.Single(features);
        // segment
        Assert.Contains(features, f =>
            f.Name == OperationFeature.F_TRACE_SEG_IN &&
            f.Value == $"{op.Id} v0:v1 1");

        // v0_3
        features = context.NodeFeatures["v0_3"];
        Assert.Single(features);
        // segment
        Assert.Contains(features, f =>
            f.Name == OperationFeature.F_TRACE_SEG_IN &&
            f.Value == $"{op.Id} v0:v1 2");

        // output nodes:
        // v1_1
        features = context.NodeFeatures["v1_1"];
        Assert.Single(features);
        // left anchor
        Assert.Contains(features, f =>
            f.Name == OperationFeature.F_TRACE_LEFT_ANCHOR &&
            f.Value == $"{op.Id} v0:v1 2,3");
        // v1_2
        features = context.NodeFeatures["v1_2"];
        Assert.Equal(2, features.Count);
        // reason
        Assert.Contains(features, f =>
            f.Name == "reason" && f.Value == "don't like BC");
        // del
        Assert.Contains(features, f =>
            f.Name == CharChainOperation.DEL_KEY &&
            f.Value == $"{op.Id} v0:v1 1");

        // v1_3
        features = context.NodeFeatures["v1_3"];
        Assert.Equal(2, features.Count);
        // reason
        Assert.Contains(features, f =>
            f.Name == "reason" && f.Value == "don't like BC");
        // del
        Assert.Contains(features, f =>
            f.Name == CharChainOperation.DEL_KEY &&
            f.Value == $"{op.Id} v0:v1 2");

        // context steps
        Assert.Single(context.Steps);
        Assert.Equal("v0", context.Steps[0].InputTag);
        Assert.Equal("v1", context.Steps[0].OutputTag);
        Assert.Same(op, context.Steps[0].Operation);
    }

    [Theory]
    [InlineData("(v0:v0) 2x2- [reason=x]", "ade", 2, 3)]
    [InlineData("(v0:v0) @1x2- [reason=x]", "ade", 2, 3)]
    [InlineData("(v0:v0) 1x2- [reason=x]", "cde", 1, 2)]
    [InlineData("(v0:v0) 4x2- [reason=x]", "abc", 4, 5)]
    [InlineData("(v0:v0) 1x5- [reason=x]", "", 1, 5)]
    [InlineData("(v0:v0) 3- [reason=x]", "abde", 3, 3)]
    [InlineData("(v0:v0) @2- [reason=x]", "abde", 3, 3)]
    [InlineData("(v0:v0) @4- [reason=x]", "abcd", 5, 5)]
    public void Execute_InPlace_DeletesAndTagsDeletedNodes(
        string operation, string expected, int firstId, int lastId)
    {
        ChainOperationContext<char> context = TestHelper.GetContext("abcde");

        CharChainOperation.ParseLines(operation)[0].Execute(context);

        Assert.Equal(expected, TestHelper.GetVersionString(
            context.Chain.GetTagNodes("v0")));
        ChainOperationContextStep step = Assert.Single(context.Steps);
        Assert.Equal(expected, step.Result);
        Assert.Equal("v0", context.LastTag);

        // only deleted nodes have the operation's features
        for (int id = 1; id <= 5; id++)
        {
            bool deleted = id >= firstId && id <= lastId;
            IList<Feature> features = context.GetNodeFeatures(id, "v0");
            Assert.Equal(deleted, features.Any(f => f.Name == "reason"));
            Assert.Equal(deleted, features.Any(
                f => f.Name == OperationMetadata.DEL_KEY));
        }
    }
}

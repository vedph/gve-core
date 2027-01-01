using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Tests for the projection of the sources of operations into the features
/// of nodes.
/// </summary>
public sealed class OperationSourceProjectionTest
{
    private static string[] GetSources(int nodeId, params string[] dsl)
    {
        ChainOperationContext<char> context = new();
        context.Chain.Reset([.. "abc".Select(
            c => new ChainNode<char>(c, c.ToString()))]);
        context.LastTag = "v0";
        foreach (string line in dsl)
        {
            CharChainOperation.Parse<CharChainOperation>(line)
                .Execute(context);
        }
        return [.. context.GetNodeFeatures(nodeId, context.LastTag)
            .Where(f => f.Name == OperationMetadata.SOURCE_KEY)
            .Select(f => f.Value!)];
    }

    [Fact]
    public void Execute_SingleSource_Projected()
    {
        Assert.Equal(["x [hand]"], GetSources(1, "1: [a=1] $x:hand"));
    }

    [Fact]
    public void Execute_ManySources_AllProjected()
    {
        Assert.Equal(["x", "y", "z"], GetSources(1, "1: [a=1] $x $y $z"));
    }

    [Fact]
    public void Execute_NewSources_ReplaceOld()
    {
        Assert.Equal(["z", "k"],
            GetSources(1, "1: [a=1] $x $y", "1: [a=2] $z $k"));
    }

    [Fact]
    public void Execute_NoSources_OldKept()
    {
        Assert.Equal(["x"], GetSources(1, "1: [a=1] $x", "1: [a=2]"));
    }
}

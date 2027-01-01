using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Gve.Text.Test;

/// <summary>
/// Tests ensuring that the methods following a whole path behave like moving
/// from node to node, whatever the links in the chain.
/// </summary>
public sealed class ChainLookupTest
{
    /// <summary>
    /// Chain which allows adding arbitrary links.
    /// </summary>
    private sealed class OpenChain : Chain<char>
    {
        public List<ChainLink<char>> InnerLinks => _links;

        public void AddLink(string tag, ChainNode<char>? source,
            ChainNode<char>? target) =>
            _links.Add(new ChainLink<char>(tag, source, target));
    }

    private static OpenChain GetChain(string text)
    {
        OpenChain chain = new();
        chain.AppendRange("", "v0",
            [.. text.Select(c => new ChainNode<char>(c))]);
        return chain;
    }

    private static string GetText(Chain<char> chain, string tag) =>
        string.Concat(chain.GetTagNodes(tag).Select(n => n.Data));

    private static void AssertSameAsStepping(Chain<char> chain)
    {
        foreach (string tag in chain.GetDistinctTags())
        {
            List<ChainNode<char>> expected = [];
            for (ChainNode<char>? n = chain.GetFirstNode(tag); n != null;
                n = chain.GetNextNode(tag, n))
            {
                expected.Add(n);
            }

            Assert.Equal(expected, chain.GetTagNodes(tag));
            Assert.Equal(expected, chain.EnumerateTagNodes(tag));
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Same(expected[i], chain.FindNodeByIndex(tag, i));
                Assert.True(chain.IsNodeBefore(tag, expected[0], expected[i]));
                Assert.Equal(i == 0,
                    chain.IsNodeBefore(tag, expected[i], expected[0]));
                Assert.True(chain.IsNodeAfter(tag, expected[i], expected[0],
                    i, i));
                Assert.False(chain.IsNodeAfter(tag, expected[i], expected[0],
                    i + 1));
            }
            Assert.Null(chain.FindNodeByIndex(tag, expected.Count));
        }
    }

    [Fact]
    public void Navigation_MoreLinksFromSameNode_FirstWins()
    {
        OpenChain chain = GetChain("abcd");
        IReadOnlyList<ChainNode<char>> n = chain.Nodes;
        // a second link from a and a second head must be ignored
        chain.AddLink("v0", n[0], n[2]);
        chain.AddLink("v0", null, n[3]);

        Assert.Equal("abcd", GetText(chain, "v0"));
        AssertSameAsStepping(chain);
    }

    [Fact]
    public void Navigation_MissingVersion_Empty()
    {
        OpenChain chain = GetChain("ab");

        Assert.Empty(chain.GetTagNodes("x"));
        Assert.Null(chain.FindNodeByIndex("x", 0));
        Assert.False(chain.IsNodeBefore("x", chain.Nodes[0], chain.Nodes[1]));
        Assert.False(chain.IsNodeAfter("x", chain.Nodes[1], chain.Nodes[0]));
        // a node is before and after itself at distance 0 in any version
        Assert.True(chain.IsNodeBefore("x", chain.Nodes[0], chain.Nodes[0]));
        Assert.True(chain.IsNodeAfter("x", chain.Nodes[0], chain.Nodes[0]));
    }

    [Fact]
    public void Navigation_LinkChangedFromOutside_IsUpToDate()
    {
        OpenChain chain = GetChain("abc");
        Assert.Equal("abc", GetText(chain, "v0"));

        // links are mutable: a => c
        ChainLink<char> link = chain.GetNodeNextLink("v0", chain.Nodes[0])!;
        link.Target = chain.Nodes[2];

        Assert.Equal("ac", GetText(chain, "v0"));
    }

    [Fact]
    public void AddVersion_ExistingAndDuplicateLinks_AddedOnceInOrder()
    {
        OpenChain chain = GetChain("abc");
        IReadOnlyList<ChainNode<char>> n = chain.Nodes;
        chain.AddLink("v0", n[0], n[1]);
        chain.AddLink("v1", n[1], n[2]);

        chain.AddVersion("v0", "v1");

        // the links from v0 follow the existing one, in their order
        Assert.Equal(
            [(2, 3), (1, 2), (0, 1), (3, 0)],
            chain.Links.Where(l => l.Tag == "v1")
                .Select(l => (l.Source?.Id ?? 0, l.Target?.Id ?? 0)));
        Assert.Equal("abc", GetText(chain, "v1"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Navigation_RandomChanges_SameAsStepping(int seed)
    {
        Random random = new(seed);
        OpenChain chain = GetChain("The red cat sits on a table");
        string tag = "v0";

        for (int i = 1; i <= 20; i++)
        {
            string next = $"v{i}";
            IList<ChainNode<char>> nodes = chain.GetTagNodes(tag);
            int a = random.Next(nodes.Count / 2 - 1);
            int b = random.Next(nodes.Count / 2, nodes.Count - 1);
            bool done = (i % 5) switch
            {
                0 => chain.DeleteRange(tag, next, nodes[a], nodes[a + 1]),
                1 => chain.InsertRangeBefore(tag, next, nodes[b],
                    [new('x'), new('y'), new('z')]),
                2 => chain.SwapRanges(tag, next, nodes[a], nodes[a + 1],
                    nodes[b], nodes[b + 1]),
                3 => chain.MoveRangeAfter(tag, next, nodes[a], nodes[a + 1],
                    nodes[b]),
                _ => chain.Replace(tag, next, nodes[b], new('w'))
            };
            Assert.True(done);
            tag = next;
        }

        AssertSameAsStepping(chain);
    }

    [Fact]
    public void Lookup_LinksChangedByDerivedClass_UpToDate()
    {
        OpenChain chain = new();
        List<ChainNode<char>> nodes = [new('a'), new('b'), new('c')];
        chain.Reset(nodes);
        Assert.Equal("abc", string.Concat(
            chain.GetTagNodes("v0").Select(n => n.Data)));

        // add
        List<ChainLink<char>> links = chain.InnerLinks;
        links.Add(new ChainLink<char>("x", null, nodes[2]));
        links.Add(new ChainLink<char>("x", nodes[2], nodes[0]));
        links.Add(new ChainLink<char>("x", nodes[0], null));
        Assert.Equal(nodes[2], chain.GetFirstNode("x"));
        Assert.Equal(nodes[0], chain.GetLastNode("x"));

        // remove the head link
        links.Remove(links.Find(l => l.IsHead)!);
        Assert.Null(chain.GetFirstNode("v0"));
        Assert.Equal(3, chain.GetLinkCount("v0"));

        // remove and add
        links.RemoveRange(links.Count - 3, 3);
        links.Insert(0, new ChainLink<char>("v0", null, nodes[0]));
        links.Add(new ChainLink<char>("y", null, nodes[1]));
        links.Add(new ChainLink<char>("y", nodes[1], null));
        Assert.False(chain.HasVersion("x"));
        Assert.Equal([nodes[1]], chain.GetTagNodes("y"));
        Assert.Equal(nodes, chain.GetTagNodes("v0"));
        Assert.Equal(["v0", "y"], chain.GetDistinctTags());
    }
}

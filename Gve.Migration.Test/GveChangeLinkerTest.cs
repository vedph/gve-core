using Gve.Text;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Gve.Migration.Test;

public sealed class GveChangeLinkerTest
{
    private static readonly XNamespace TEI = "http://www.tei-c.org/ns/1.0";
    private static readonly XName XML_ID = XNamespace.Xml + "id";

    private static GveRenderingPipeline GetPipeline(string options,
        string flavor = "default")
    {
        JsonNode root = JsonNode.Parse(
            GveRenderingFactory.GetPresetConfiguration())!;
        foreach (JsonNode? renderer in root["TextTreeRenderers"]!.AsArray())
        {
            if (!renderer!["Keys"]!.GetValue<string>().StartsWith("version"))
                continue;
            JsonObject target = renderer["Options"] as JsonObject ?? [];
            foreach (var (key, value) in JsonNode.Parse(options)!.AsObject())
                target[key] = value?.DeepClone();
            if (target.Parent == null) renderer["Options"] = target;
        }
        GveRenderingPipeline pipeline = GveRenderingFactory
            .Create(root.ToJsonString()).GetPipeline(flavor);
        pipeline.TreeBuilder.StagedOnly = false;
        return pipeline;
    }

    private static async Task<XElement> RenderAsync(
        GveRenderingPipeline pipeline, string text, string? tag,
        params string[] dsl)
    {
        ChainOperationContext<char> context = new();
        context.Chain.Reset(TestHelper.GetNodesFrom(text));
        context.LastTag = "v0";
        List<CharChainOperation> operations = [];
        foreach (string line in dsl)
        {
            CharChainOperation op =
                CharChainOperation.Parse<CharChainOperation>(line);
            op.Id = $"{operations.Count + 1}";
            op.Execute(context);
            operations.Add(op);
        }
        if (tag != null) pipeline.TreeBuilder.VersionTags = [tag];
        GveRendition rendition = await pipeline.RenderAsync(
            context, operations);
        return rendition.Versions!;
    }

    private const string BOTH =
        "{\"JoinChanges\":true,\"ListTranspositions\":true}";

    /// <summary>
    /// Gets the links as OPID(text, text...), using the text of each target.
    /// </summary>
    private static string[] GetLinks(XElement root, string name)
    {
        Dictionary<string, XElement> targets = root.Descendants()
            .Where(e => e.Attribute(XML_ID) != null)
            .ToDictionary(e => "#" + e.Attribute(XML_ID)!.Value);

        return [.. root.Descendants(TEI + name).Select(link =>
        {
            IEnumerable<string> pointers = name == "transpose"
                ? link.Elements(TEI + "ptr")
                    .Select(p => p.Attribute("target")!.Value)
                : link.Attribute("target")!.Value.Split(' ');
            return link.Attribute("source")!.Value["#op-".Length..] + ": " +
                string.Join(" ", pointers.Select(p =>
                    (targets[p].Name.LocalName == "del" ? "-" : "+")
                    + targets[p].Value));
        })];
    }

    [Theory]
    [InlineData("default")]
    [InlineData("default-lines")]
    [InlineData("blocks")]
    public async Task Render_Default_NoLinks(string flavor)
    {
        GveRenderingPipeline pipeline =
            GveRenderingFactory.Create().GetPipeline(flavor);
        pipeline.TreeBuilder.StagedOnly = false;

        XElement root = await RenderAsync(pipeline, "abcdef", null,
            "1x2<>5x2", "3>]4");

        Assert.Empty(root.Descendants(TEI + "substJoin"));
        Assert.Empty(root.Descendants(TEI + "listTranspose"));
        Assert.DoesNotContain(root.DescendantsAndSelf(),
            e => e.Attribute(XML_ID) != null);
    }

    [Theory]
    // a single element, or a single subst, is not joined
    [InlineData("2-")]
    [InlineData("2+]X")]
    [InlineData("2=X")]
    // moves
    [InlineData("2>]4", "1: -b +b")]
    [InlineData("4x2>[1", "1: +de -de")]
    // both places of a swap
    [InlineData("1x2<>5x2", "1: -ab +ef -ef +ab")]
    public async Task Render_Join_Ok(string dsl, params string[] expected)
    {
        XElement root = await RenderAsync(GetPipeline(BOTH), "abcdef",
            "v1", dsl);
        Assert.Equal(expected, GetLinks(root, "substJoin"));
    }

    [Fact]
    public async Task Render_SplitDeletion_Joined()
    {
        // the deletion of Xc is split by the replacement of b
        XElement root = await RenderAsync(GetPipeline(BOTH), "abcd", "v2",
            "2=X", "5x2-");
        Assert.Equal(["2: -X -c"], GetLinks(root, "substJoin"));
    }

    [Fact]
    public async Task Render_NoSubst_Joined()
    {
        XElement root = await RenderAsync(GetPipeline(
            "{\"JoinChanges\":true,\"SubstElement\":\"\"}"), "abc", "v1",
            "2=X");
        Assert.Equal(["1: -b +X"], GetLinks(root, "substJoin"));
    }

    [Theory]
    [InlineData("1x2<>5x2", "1: -ef -ab")]
    // pointers depend on places, not on the order used in the operation
    [InlineData("5x2<>1x2", "1: -ef -ab")]
    // adjacent segments
    [InlineData("2<>3", "1: -c -b")]
    // a move has no second segment
    [InlineData("2>]4")]
    public async Task Render_Transpose_OrderAfterSwap(string dsl,
        params string[] expected)
    {
        XElement root = await RenderAsync(GetPipeline(BOTH), "abcdef",
            "v1", dsl);
        Assert.Equal(expected, GetLinks(root, "transpose"));
    }

    [Fact]
    public async Task Render_TransposeLineEnd_Ok()
    {
        // once swapped, the line end has no element for its addition
        XElement root = await RenderAsync(GetPipeline(BOTH, "default-lines"),
            "ab\ncd", "v1", "1<>3");

        XElement transpose = Assert.Single(root.Descendants(TEI + "transpose"));
        XElement[] deleted = [.. transpose.Elements().Select(p => root
            .Descendants(TEI + "del").Single(d => "#" + d.Attribute(XML_ID)
                ?.Value == p.Attribute("target")!.Value))];
        Assert.Equal(2, deleted.Length);
        Assert.NotNull(deleted[0].Element(TEI + "lb"));
        Assert.Equal("a", deleted[1].Value);
    }

    [Fact]
    public async Task Render_Options_Independent()
    {
        XElement root = await RenderAsync(GetPipeline(
            "{\"ListTranspositions\":true}"), "abcd", "v1", "1<>3");
        Assert.Empty(root.Descendants(TEI + "substJoin"));
        Assert.Single(root.Descendants(TEI + "transpose"));
        // only the targets have an ID
        Assert.DoesNotContain(root.Descendants(TEI + "add"),
            e => e.Attribute(XML_ID) != null);

        root = await RenderAsync(GetPipeline(
            "{\"JoinChanges\":true}"), "abcd", "v1", "1<>3");
        Assert.Single(root.Descendants(TEI + "substJoin"));
        Assert.Empty(root.Descendants(TEI + "listTranspose"));
    }

    [Theory]
    [InlineData("default", "mod")]
    [InlineData("default-lines", "mod")]
    [InlineData("blocks", "ab")]
    public async Task Render_Versions_LinksAtEndWithUniqueIds(string flavor,
        string versionName)
    {
        XElement root = await RenderAsync(GetPipeline(BOTH, flavor),
            "ab\ncd\nef", null, "1x3<>7x2", "4>]5");

        XElement[] versions = [.. root.Descendants(TEI + versionName)
            .Where(v => v.Attribute("n")!.Value != "v0")];
        Assert.Equal(2, versions.Length);
        foreach (XElement version in versions)
        {
            Assert.Equal("listTranspose",
                version.Elements().Last().Name.LocalName);
            string prefix = $"#ch-{version.Attribute("n")!.Value}-";
            Assert.All(version.Descendants(TEI + "ptr"), p =>
                Assert.StartsWith(prefix, p.Attribute("target")!.Value));
        }
        // this throws if IDs are not unique, or pointers are broken
        Assert.Equal(3, GetLinks(root, "substJoin").Length);
        Assert.Equal(2, GetLinks(root, "transpose").Length);
    }

    [Fact]
    public async Task Render_LinksDoNotChangeTheRest()
    {
        string[] dsl = ["1x2<>5x2", "3=XY", "4>[1"];
        XElement plain = await RenderAsync(GetPipeline("{}"), "abcdef",
            null, dsl);
        XElement linked = await RenderAsync(GetPipeline(BOTH), "abcdef",
            null, dsl);
        Assert.NotEmpty(linked.Descendants(TEI + "substJoin"));

        linked.Descendants().Where(e => e.Name.LocalName is
            "substJoin" or "listTranspose").Remove();
        foreach (XElement e in linked.Descendants())
            e.SetAttributeValue(XML_ID, null);

        Assert.Equal(plain.ToString(SaveOptions.DisableFormatting),
            linked.ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public async Task Render_ChangeIdPrefix_Used()
    {
        XElement root = await RenderAsync(GetPipeline(
            "{\"JoinChanges\":true,\"ChangeIdPrefix\":\"x_\"}"), "abc",
            "v1", "1>]3");
        Assert.Equal("#x_v1-1 #x_v1-2", root.Descendants(TEI + "substJoin")
            .Single().Attribute("target")!.Value);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("a b")]
    [InlineData("")]
    public void Configure_InvalidPrefix_Throws(string prefix)
    {
        Assert.Throws<ArgumentException>(() => new GveTeiTextTreeRenderer()
            .Configure(new GveTeiTextTreeRendererOptions
            {
                ChangeIdPrefix = prefix
            }));
    }
}

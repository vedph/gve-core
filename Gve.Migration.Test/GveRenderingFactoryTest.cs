using Fusi.Tools.Configuration;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Gve.Migration.Test;

/// <summary>
/// A custom structure, to test components from other assemblies.
/// </summary>
[Tag("text-tree-renderer.composite.test-list")]
public sealed class TestListTextTreeRenderer : GveTeiCompositeTextTreeRenderer
{
    protected override XElement CreateRoot() => new("list");

    protected override void AddVersion(XElement root, string? tag,
        XElement content) =>
        root.Add(new XElement("item", $"{tag}: ", content.Nodes()));
}

public sealed class GveRenderingFactoryTest
{
    private static readonly XNamespace TEI = "http://www.tei-c.org/ns/1.0";
    private const string NS = " xmlns=\"http://www.tei-c.org/ns/1.0\"";

    private static (ChainOperationContext<char>, List<CharChainOperation>)
        Execute(string text, params string[] dsl)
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
        return (context, operations);
    }

    private static async Task<GveRendition> RenderAsync(string? json,
        string flavor, string text, params string[] dsl)
    {
        var (context, operations) = Execute(text, dsl);
        using GveRenderingFactory factory = GveRenderingFactory.Create(json,
            typeof(GveRenderingFactoryTest).Assembly);
        return await factory.GetPipeline(flavor)
            .RenderAsync(context, operations);
    }

    /// <summary>
    /// Gets a configuration with a flavor named x, whose output is just the
    /// versions.
    /// </summary>
    private static string GetConfig(string rendererOptions = "{}",
        string innerOptions = "{}", string flavorOptions = "{}",
        string rendererId = "text-tree-renderer.composite.gve-tei-app")
    {
        JsonObject root = JsonNode.Parse(
            GveRenderingFactory.GetPresetConfiguration())!.AsObject();

        JsonObject renderer = JsonNode.Parse(rendererOptions)!.AsObject();
        renderer.TryAdd("InnerKey", "x-inner");
        JsonObject flavor = JsonNode.Parse(flavorOptions)!.AsObject();
        flavor.TryAdd("TextTreeRendererKey", "x");
        flavor.TryAdd("TextTreeFilterKeys", new JsonArray("merge"));

        root["TextTreeRenderers"]!.AsArray().Add(new JsonObject
        {
            ["Keys"] = "x",
            ["Id"] = rendererId,
            ["Options"] = renderer
        });
        root["TextTreeRenderers"]!.AsArray().Add(new JsonObject
        {
            ["Keys"] = "x-inner",
            ["Id"] = "text-tree-renderer.gve-tei",
            ["Options"] = JsonNode.Parse(innerOptions)
        });
        root["TextFilters"] = JsonNode.Parse("""
            [{ "Keys": "rep", "Id": "text-filter.str.replacer", "Options": {
               "Replacements": [{ "Source": "rdg", "Target": "RDG" }] } }]
            """);
        root["DocumentTemplates"]!.AsArray().Add(JsonNode.Parse("""
            { "Keys": "bad-xml", "Template": [ "<a><?gve-versions?>" ] }
            """));
        root["DocumentTemplates"]!.AsArray().Add(JsonNode.Parse("""
            { "Keys": "no-versions", "Template": [ "<a/>" ] }
            """));
        root["DocumentTemplates"]!.AsArray().Add(JsonNode.Parse("""
            { "Keys": "prolog", "Template": [
              "<?xml version='1.0' encoding='utf-8'?>", "<?xml-model href='x'?>",
              "<a><?gve-versions?><?gve-operations?></a>" ] }
            """));
        root["Flavors"]!.AsArray().Add(new JsonObject
        {
            ["Keys"] = "x",
            ["Options"] = flavor
        });
        return root.ToJsonString();
    }

    private static string Compact(string? xml) =>
        xml!.Replace("\n", "").Replace(NS, "");

    private static async Task<string> RenderXAsync(string config) =>
        Compact((await RenderAsync(config, "x", "ab",
            "2=\"X\" [*version^:=alpha]")).Text);

    #region Presets
    [Fact]
    public void GetFlavorKeys_Presets()
    {
        using GveRenderingFactory factory = GveRenderingFactory.Create();
        Assert.Equal(["default", "default-lines", "blocks"],
            factory.GetFlavorKeys());
    }

    [Theory]
    [InlineData("default")]
    [InlineData("default-lines")]
    [InlineData("blocks")]
    public async Task Render_Preset_DocumentWithResolvedPointers(string flavor)
    {
        GveRendition rendition = await RenderAsync(null, flavor, "ab\ncd",
            "2=\"X\" [*version^:=alpha]", "4- [*version^:=beta]");

        XElement tei = XElement.Parse(rendition.Text!);
        Assert.Equal(TEI + "TEI", tei.Name);
        Assert.Empty(tei.DescendantNodes().OfType<XProcessingInstruction>());
        HashSet<string> ids = [.. tei.Descendants(TEI + "change").Select(
            c => "#" + c.Attribute(XNamespace.Xml + "id")!.Value)];
        Assert.Equal(["#op-1", "#op-2"], ids);
        Assert.Equal(ids, [.. tei.Descendants().Attributes("source")
            .Select(a => a.Value)]);
        // no platform-specific newlines
        Assert.DoesNotContain('\r', rendition.Text!);
    }

    [Fact]
    public async Task Render_Default_Ok()
    {
        GveRendition rendition = await RenderAsync(null, "default", "ab\nc",
            "2=\"X\" [*version^:=alpha]", "1- [*version^:=beta]");
        Assert.Equal("<p><app>\n" +
            "<lem><mod n=\"v2\"><del source=\"#op-2\">a</del>" +
            "<subst source=\"#op-1\"><del source=\"#op-1\">b</del>" +
            "<add source=\"#op-1\">X</add></subst>\nc</mod></lem>\n" +
            "<rdg><mod n=\"v1\">a" +
            "<subst source=\"#op-1\"><del source=\"#op-1\">b</del>" +
            "<add source=\"#op-1\">X</add></subst>\nc</mod></rdg>\n" +
            "</app></p>",
            rendition.Versions!.ToString(SaveOptions.DisableFormatting)
                .Replace("\r", "").Replace(NS, ""));
    }

    [Fact]
    public async Task Render_NoVersions_Null()
    {
        // no staged version
        GveRendition rendition = await RenderAsync(null, "default", "ab", "1-");
        Assert.Null(rendition.Versions);
        Assert.Null(rendition.Text);
        Assert.NotNull(rendition.Operations);
    }

    [Fact]
    public async Task Render_Twice_Same()
    {
        var (context, operations) = Execute("ab", "1- [*version^:=alpha]");
        using GveRenderingFactory factory = GveRenderingFactory.Create();
        GveRenderingPipeline pipeline = factory.GetPipeline();
        string? first = (await pipeline.RenderAsync(context, operations)).Text;
        Assert.NotNull(first);
        Assert.Equal(first,
            (await pipeline.RenderAsync(context, operations)).Text);
    }
    #endregion

    #region Options
    [Theory]
    // app layout
    [InlineData("{}", "{}", "<app><rdg><mod n=\"v1\">a<subst source=\"#op-1\">" +
        "<del source=\"#op-1\">b</del><add source=\"#op-1\">X</add></subst>" +
        "</mod></rdg></app>")]
    [InlineData("""{"VersionElement":"","PreferredTag":"v1"}""",
        """{"SourceAttribute":""}""",
        "<app><lem n=\"v1\">a<subst><del>b</del><add>X</add></subst></lem></app>")]
    [InlineData("""{"VersionElement":"seg","VersionAttribute":"type"}""",
        """{"SubstElement":"","SourceAttribute":"change"}""",
        "<app><rdg><seg type=\"v1\">a<del change=\"#op-1\">b</del>" +
        "<add change=\"#op-1\">X</add></seg></rdg></app>")]
    [InlineData("""{"VersionAttribute":"","WrapperElement":"ab"}""",
        """
        {"SourceAttribute":"","DelElement":"my:cut","AddElement":"my:put",
         "SubstElement":"my:swap","Namespaces":{"my":"http://x.org"}}
        """,
        "<ab><app><rdg><mod>a<swap xmlns=\"http://x.org\"><cut>b</cut>" +
        "<put>X</put></swap></mod></rdg></app></ab>")]
    public async Task Render_AppOptions_Ok(string options, string innerOptions,
        string expected)
    {
        Assert.Equal(expected,
            await RenderXAsync(GetConfig(options, innerOptions)));
    }

    [Theory]
    [InlineData("{}", "<div><ab type=\"version\" n=\"v1\">a<subst><del>b</del>" +
        "<add>X</add></subst></ab></div>")]
    [InlineData("""
        {"RootElement":"body","BlockElement":"p","BlockType":"",
         "VersionAttribute":"corresp"}
        """, "<body><p corresp=\"v1\">a<subst><del>b</del><add>X</add></subst>" +
        "</p></body>")]
    public async Task Render_BlockOptions_Ok(string options, string expected)
    {
        Assert.Equal(expected, await RenderXAsync(GetConfig(options,
            """{"SourceAttribute":""}""",
            rendererId: "text-tree-renderer.composite.gve-tei-block")));
    }

    [Theory]
    [InlineData("""{"LineElement":"tei:l"}""", "<l>aX</l><l>b</l>")]
    [InlineData("""{"LineBreakElement":"tei:lb"}""", "aX<lb />b")]
    public async Task Render_Lines_Ok(string innerOptions, string expected)
    {
        GveRendition rendition = await RenderAsync(GetConfig("{}", innerOptions,
            "{}"),
            "x", "a\nb", "1+]\"X\" [*version^:=alpha]");
        Assert.Equal("<app><rdg><mod n=\"v1\">" + expected.Replace("X",
            "<add source=\"#op-1\">X</add>") + "</mod></rdg></app>",
            Compact(rendition.Text));
    }

    [Fact]
    public async Task Render_OperationIdPrefix_SameInPointersAndList()
    {
        GveRendition rendition = await RenderAsync(GetConfig(
            flavorOptions: """{"OperationIdPrefix":"z"}"""),
            "x", "ab", "1- [*version^:=alpha]");
        Assert.Equal("#z1", rendition.Versions!.Descendants(TEI + "del")
            .Single().Attribute("source")!.Value);
        Assert.Equal("z1", rendition.Operations!.Elements().Single()
            .Attribute(XNamespace.Xml + "id")!.Value);
    }

    [Fact]
    public async Task Render_TreeBuilderOptions_Ok()
    {
        GveRendition rendition = await RenderAsync(GetConfig(flavorOptions:
            """{"TreeBuilder":{"StagedOnly":false,"VersionTags":["v0","v2"]}}"""),
            "x", "ab", "1-", "2-", "(v1:) 2=X [*version^:=alpha]");
        Assert.Equal(1, rendition.Versions!.Descendants(TEI + "mod")
            .Count(m => m.Attribute("n")!.Value == "v0"));
        Assert.DoesNotContain(rendition.Versions.Descendants(TEI + "mod"),
            m => m.Attribute("n")!.Value is "v1" or "v3");
    }

    [Fact]
    public async Task Render_TextFilter_Applied()
    {
        string text = await RenderXAsync(GetConfig(
            flavorOptions: """{"TextFilterKeys":["rep"]}"""));
        Assert.StartsWith("<app><RDG>", text);
    }

    [Fact]
    public async Task Render_TemplateProlog_Kept()
    {
        string text = await RenderXAsync(GetConfig(
            flavorOptions: """{"DocumentTemplateKey":"prolog"}"""));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<?xml-model href='x'?><a><app>", text);
        Assert.EndsWith("</listChange></a>", text);
    }

    [Fact]
    public async Task Render_CustomComponent_Ok()
    {
        Assert.Equal("<list><item>v1: a<subst><del>b</del><add>X</add></subst>" +
            "</item></list>", (await RenderXAsync(GetConfig(innerOptions:
                """{"SourceAttribute":""}""",
                rendererId: "text-tree-renderer.composite.test-list"))));
    }
    #endregion

    #region Errors
    [Theory]
    [InlineData("""{"InnerKey":"none"}""", "{}", "{}", "none")]
    [InlineData("""{"InnerKey":"x"}""", "{}", "{}", "single version")]
    [InlineData("""{"PreferedTag":"v1"}""", "{}", "{}", "PreferedTag")]
    [InlineData("{}", """{"AddElment":"x"}""", "{}", "AddElment")]
    [InlineData("{}", "{}", """{"Foo":"x"}""", "Foo")]
    [InlineData("{}", "{}", """{"TreeBuilder":{"Foo":"x"}}""", "Foo")]
    [InlineData("{}", "{}", """{"TextTreeRendererKey":"none"}""", "none")]
    [InlineData("{}", "{}", """{"TextTreeRendererKey":""}""",
        "TextTreeRendererKey")]
    [InlineData("{}", "{}", """{"TextTreeRendererKey":"version"}""",
        "single version")]
    [InlineData("{}", "{}", """{"TextTreeFilterKeys":["none"]}""", "none")]
    [InlineData("{}", "{}", """{"TextFilterKeys":["none"]}""", "none")]
    [InlineData("{}", "{}", """{"DocumentTemplateKey":"none"}""", "none")]
    [InlineData("{}", "{}", """{"DocumentTemplateKey":"bad-xml"}""", "bad-xml")]
    [InlineData("{}", "{}", """{"DocumentTemplateKey":"no-versions"}""",
        "gve-versions")]
    public void GetPipeline_Invalid_Throws(string options, string innerOptions,
        string flavorOptions, string message)
    {
        using GveRenderingFactory factory = GveRenderingFactory.Create(
            GetConfig(options, innerOptions, flavorOptions));
        ComponentFactoryException ex = Assert.Throws<ComponentFactoryException>(
            () => factory.GetPipeline("x"));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void GetPipeline_UnknownId_Throws()
    {
        using GveRenderingFactory factory = GveRenderingFactory.Create(
            GetConfig(rendererId: "none"));
        Assert.ThrowsAny<Exception>(() => factory.GetPipeline("x"));
    }

    [Fact]
    public void GetPipeline_UnknownFlavor_Throws()
    {
        using GveRenderingFactory factory = GveRenderingFactory.Create();
        Assert.Throws<ComponentFactoryException>(
            () => factory.GetPipeline("none"));
    }

    [Theory]
    [InlineData("no:add")]
    [InlineData("tei:a b")]
    public void Render_InvalidName_Throws(string name)
    {
        Assert.Throws<ArgumentException>(() => new GveTeiTextTreeRenderer()
            .Configure(new GveTeiTextTreeRendererOptions
            {
                AddElement = name
            }));
    }

    [Fact]
    public async Task Render_DeletedLineBreak_InsideDel()
    {
        GveRendition rendition = await RenderAsync(GetConfig("{}",
            """{"LineBreakElement":"tei:lb"}"""), "x", "a\nb",
            "2- [*version^:=alpha]");
        Assert.Equal("<app><rdg><mod n=\"v1\">a<del source=\"#op-1\"><lb />" +
            "</del>b</mod></rdg></app>", Compact(rendition.Text));
    }

    [Theory]
    // deleted line end: a single line
    [InlineData("a\nb", "2-", "<l>a<del><lb /></del>b</l>")]
    [InlineData("a\nb", "1x3-", "<l><del>a<lb />b</del></l>")]
    // replaced by another one
    [InlineData("a\nb", "2=\"\n\"", "<l>a<del><lb /></del></l><l>b</l>")]
    [InlineData("a\nb", "2=\" \"",
        "<l>a<subst><del><lb /></del><add> </add></subst>b</l>")]
    // added
    [InlineData("ab", "1+]\"\n\"", "<l>a</l><l>b</l>")]
    [InlineData("ab", "1+]\"X\nY\"", "<l>a<add>X</add></l><l><add>Y</add>b</l>")]
    // blank lines
    [InlineData("a\n\nb", "1-", "<l><del>a</del></l><l /><l>b</l>")]
    // swapped lines
    [InlineData("a\nb\nc", "1x2<>3x2", "<l><subst><del>a<lb /></del>" +
        "<add>b</add></subst></l><l><subst><del>b<lb /></del><add>a</add>" +
        "</subst></l><l>c</l>")]
    public async Task Render_LineElements_AreThoseOfVersion(string text,
        string dsl, string expected)
    {
        foreach (string filters in new[] { "[\"merge\"]", "[]" })
        {
            GveRendition rendition = await RenderAsync(GetConfig("{}",
                """{"LineElement":"tei:l","SourceAttribute":""}""",
                $$"""{"TextTreeFilterKeys":{{filters}}}"""),
                "x", text, dsl + " [*version^:=alpha]");
            string xml = rendition.Versions!.ToString(
                SaveOptions.DisableFormatting).Replace("\r", "")
                .Replace("\n", "").Replace(NS, "");
            Assert.Equal("<app><rdg><mod n=\"v1\">" + expected +
                "</mod></rdg></app>", xml);
        }
    }

    [Fact]
    public async Task Render_LineFilter_Throws()
    {
        string json = GetConfig("{}", """{"LineElement":"tei:l"}""",
            """{"TextTreeFilterKeys":["merge","lines"]}""").Replace(
            "\"TextTreeFilters\":[", """
            "TextTreeFilters":[{ "Keys": "lines",
              "Id": "it.vedph.text-tree-filter.block-linear" },
            """);
        InvalidOperationException ex =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => RenderAsync(json, "x", "a\nb",
                    "1- [*version^:=alpha]"));
        Assert.Contains("line", ex.Message);
    }
    #endregion
}

using Fusi.Tools.Configuration;
using Gve.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Gve.Migration.Test;

/// <summary>
/// Tests for the selection and rendition of features.
/// </summary>
public sealed class GveFeatureMappingTest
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

    private static async Task<GveRendition> RenderAsync(string json,
        string flavor, string text, params string[] dsl)
    {
        var (context, operations) = Execute(text, dsl);
        using GveRenderingFactory factory = GveRenderingFactory.Create(json);
        return await factory.GetPipeline(flavor)
            .RenderAsync(context, operations);
    }

    /// <summary>
    /// Gets a configuration with a flavor named x, using all the specified
    /// mappings, without operation pointers and code.
    /// </summary>
    private static string GetConfig(params string[] mappings)
    {
        JsonObject root = JsonNode.Parse(
            GveRenderingFactory.GetPresetConfiguration())!.AsObject();
        JsonArray section = [];
        JsonArray keys = [];
        foreach (string mapping in mappings)
        {
            string key = $"m{section.Count}";
            section.Add(new JsonObject
            {
                ["Keys"] = key,
                ["Options"] = JsonNode.Parse(mapping)
            });
            keys.Add(key);
        }
        root["FeatureMappings"] = section;
        JsonArray renderers = root["TextTreeRenderers"]!.AsArray();
        renderers.Add(JsonNode.Parse("""
            { "Keys": "x-in", "Id": "text-tree-renderer.gve-tei",
              "Options": { "SourceAttribute": "" } }
            """));
        renderers.Add(JsonNode.Parse("""
            { "Keys": "x", "Id": "text-tree-renderer.composite.gve-tei-block",
              "Options": { "InnerKey": "x-in", "BlockType": "" } }
            """));
        root["Flavors"] = new JsonArray(new JsonObject
        {
            ["Keys"] = "x",
            ["Options"] = new JsonObject
            {
                ["TextTreeFilterKeys"] = new JsonArray("merge"),
                ["TextTreeRendererKey"] = "x",
                ["IncludeOperationCode"] = false,
                ["FeatureMappingKeys"] = keys
            }
        });
        return root.ToJsonString();
    }

    private static string GetXml(XElement element) =>
        element.ToString(SaveOptions.DisableFormatting)
            .Replace("\r", "").Replace("\n", "").Replace(NS, "");

    /// <summary>Gets the content of the last version.</summary>
    private static string GetLast(GveRendition rendition) =>
        GetXml(rendition.Versions!.Elements().Last());

    private static string GetOperation(GveRendition rendition, int index = 0) =>
        GetXml(rendition.Operations!.Elements().ElementAt(index));

    private const string V = " [*version^:=alpha ";

    #region Operation
    [Theory]
    // generic pairs: all the features, including rank and sources
    [InlineData("""
        {"Target":"Operation","Wrapper":"<fs/>",
         "Element":"<f name='{name}'><string>{value}</string></f>"}
        """,
        "<fs><f name=\"version\"><string>alpha</string></f>" +
        "<f name=\"reason\"><string>metrical</string></f>" +
        "<f name=\"note\"><string>a &lt; b</string></f>" +
        "<f name=\"r_bold\"><string>1</string></f>" +
        "<f name=\"flag\"><string>true</string></f>" +
        "<f name=\"rank\"><string>2</string></f>" +
        "<f name=\"source\"><string>goethe1 [hand] (1) sure</string></f>" +
        "<f name=\"source\"><string>ed</string></f></fs>")]
    // selection by name
    [InlineData("""
        {"Target":"Operation","Names":["reason","r_*"],
         "Element":"<note type='{name}'>{value}</note>"}
        """, "<note type=\"reason\">metrical</note><note type=\"r_bold\">1</note>")]
    [InlineData("""
        {"Target":"Operation","ExcludedNames":["r_*","version","note","flag",
         "rank","source"],"Element":"<note type='{name}'>{value}</note>"}
        """, "<note type=\"reason\">metrical</note>")]
    // computed features must be explicitly selected
    [InlineData("""
        {"Target":"Operation","Names":["group","input-version",
         "output-version"],"Element":"<idno type='{name}'>{value}</idno>"}
        """, "<idno type=\"group\">g1</idno>" +
        "<idno type=\"input-version\">v0</idno>" +
        "<idno type=\"output-version\">v1</idno>")]
    // data of sources: attributes without data are omitted
    [InlineData("""
        {"Target":"Operation","Names":["source"],
         "Element":"<ref target='#{id}' type='{type}' n='{rank}'>{note}</ref>"}
        """, "<ref target=\"#goethe1\" type=\"hand\" n=\"1\">sure</ref>" +
        "<ref target=\"#ed\"></ref>")]
    // nothing selected: no wrapper
    [InlineData("""
        {"Target":"Operation","Names":["none"],"Wrapper":"<fs/>",
         "Element":"<f name='{name}'/>"}
        """, "")]
    public async Task Render_OperationElements_Ok(string mapping,
        string expected)
    {
        GveRendition rendition = await RenderAsync(GetConfig(mapping), "x",
            "ab", "1-^2@g1" + V +
            "reason=metrical note=\"a < b\" r_bold=1 flag !old] " +
            "$goethe1:hand:1:\"sure\" $ed");
        string xml = GetOperation(rendition);
        // an empty element might be serialized in two ways
        Assert.Equal("<change xml:id=\"op-1\" type=\"delete\">" + expected
            + "</change>", xml.Replace(" />", "></ref>")
            .Replace("type=\"delete\"></ref>", "type=\"delete\"></change>"));
    }

    [Fact]
    public async Task Render_OperationAttributes_JoinedFromManyRules()
    {
        GveRendition rendition = await RenderAsync(GetConfig(
            """{"Target":"Operation","Names":["a"],"Attribute":"rend"}""",
            """
            {"Target":"Operation","Names":["b"],"Attribute":"rend",
             "Value":"{name}-{value}"}
            """,
            """{"Target":"Operation","Names":["a"],"Attribute":"xml:lang","FirstOnly":true}"""),
            "x", "ab", "1-" + V + "a=1 b=2 a=3 a=1]");
        XElement change = rendition.Operations!.Elements().Single();
        Assert.Equal("1 3 b-2", change.Attribute("rend")!.Value);
        Assert.Equal("1", change.Attribute(XNamespace.Xml + "lang")!.Value);
    }

    [Fact]
    public async Task Render_ReservedAttribute_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderAsync(
            GetConfig("""
                {"Target":"Operation","Names":["a"],"Attribute":"type"}
                """), "x", "ab", "1-" + V + "a=1]"));
    }
    #endregion

    #region Change
    private const string REASON =
        """{"Target":"Change","Names":["reason"],"Attribute":"cause"}""";

    [Fact]
    public async Task Render_Change_AttributesInAddAndDel()
    {
        Assert.Equal("<ab n=\"v1\"><subst><del cause=\"m\">a</del>" +
            "<add cause=\"m\">X</add></subst>b</ab>",
            GetLast(await RenderAsync(GetConfig(REASON), "x", "ab",
                "1=X" + V + "reason=m]")));
    }

    [Fact]
    public async Task Render_Change_EachHasItsOwnOperation()
    {
        // the reason of the first operation must not go to the second one,
        // even if features are accumulated in the versions
        Assert.Equal("<ab n=\"v2\"><subst><del cause=\"m\">a</del>" +
            "<add cause=\"m\"><subst><del>X</del><add>Y</add></subst></add>" +
            "</subst>b</ab>",
            GetLast(await RenderAsync(GetConfig(REASON), "x", "ab",
                "1=X [reason=m]", "3=Y [*version^:=alpha]")));
    }

    [Theory]
    [InlineData("""["Insertion"]""", "<subst><del>a</del><add cause=\"m\">X</add></subst>")]
    [InlineData("""["Substitution"]""", "<subst cause=\"m\"><del>a</del><add>X</add></subst>")]
    public async Task Render_Change_Types(string changes, string expected)
    {
        Assert.Equal($"<ab n=\"v1\">{expected}b</ab>",
            GetLast(await RenderAsync(GetConfig($$"""
                {"Target":"Change","Names":["reason"],"Attribute":"cause",
                 "Changes":{{changes}}}
                """), "x", "ab", "1=X" + V + "reason=m]")));
    }

    [Fact]
    public async Task Render_Change_ValuesMapped()
    {
        string config = GetConfig("""
            {"Target":"Change","SourceTypes":["hand"],"Attribute":"hand",
             "Value":"#{id}","FirstOnly":true,"Values":{"g1":"goethe"}}
            """, """
            {"Target":"Change","Names":["immediate"],"Attribute":"instant",
             "Values":{"1":"true"},"MappedValuesOnly":true}
            """);
        Assert.Equal("<ab n=\"v1\"><del hand=\"#goethe\" instant=\"true\">a</del>" +
            "b</ab>", GetLast(await RenderAsync(config, "x", "ab",
                "1-" + V + "immediate=1] $ed $g1:hand $g2:hand")));
        Assert.Equal("<ab n=\"v1\"><del hand=\"#g2\">a</del>b</ab>",
            GetLast(await RenderAsync(config, "x", "ab",
                "1-" + V + "immediate=maybe] $g2:hand")));
    }

    [Fact]
    public async Task Render_SplitChange_AttributesInAllElementsInFirst()
    {
        // the second deletion is split by the first replacement
        Assert.Equal("<ab n=\"v2\">a<subst><del>b</del>" +
            "<add><del cause=\"m\">Y<note>m</note></del></add></subst>" +
            "<del cause=\"m\">c</del></ab>",
            GetLast(await RenderAsync(GetConfig(REASON, """
                {"Target":"Change","Names":["reason"],
                 "Element":"<note>{value}</note>"}
                """), "x", "abc", "2=Y", "4x2-" + V + "reason=m]")));
    }
    #endregion

    #region Version
    [Fact]
    public async Task Render_Version_OnlyItsFeatures()
    {
        GveRendition rendition = await RenderAsync(GetConfig("""
            {"Target":"Version","Names":["version"],"Attribute":"type"}
            """, """
            {"Target":"Version","Names":["log"],"Wrapper":"<fs/>",
             "Element":"<f name='{name}'>{value}</f>"}
            """), "x", "ab",
            "1=X [*version^:=alpha *log=one]", "2=Y [*version^:=beta *log=two]");
        List<XElement> versions = [.. rendition.Versions!.Elements()];
        Assert.Equal(["alpha", "beta"],
            versions.Select(v => v.Attribute("type")!.Value));
        Assert.StartsWith("<ab n=\"v1\" type=\"alpha\"><fs>" +
            "<f name=\"log\">one</f></fs><subst>", GetXml(versions[0]));
        Assert.StartsWith("<ab n=\"v2\" type=\"beta\"><fs>" +
            "<f name=\"log\">one</f><f name=\"log\">two</f></fs><subst>",
            GetXml(versions[1]));
    }
    #endregion

    [Fact]
    public async Task Render_Version_OnlyItsOwnStageName()
    {
        // names are accumulated when not short-lived nor single
        GveRendition rendition = await RenderAsync(GetConfig("""
            {"Target":"Version","Names":["version"],"Attribute":"type"}
            """), "x", "ab", "1=X [*version=alpha]", "2=Y [*version=beta]");
        Assert.Equal(["alpha", "beta"], rendition.Versions!.Elements()
            .Select(v => v.Attribute("type")!.Value));
    }

    [Fact]
    public async Task Render_Version_Previous()
    {
        GveRendition rendition = await RenderAsync(GetConfig("""
            {"Target":"Version","Names":["previous-version"],"Attribute":"prev"}
            """, """
            {"Target":"Version","Names":["previous-stage"],"Attribute":"ana"}
            """), "x", "abc", "1=X [*version^:=alpha]", "2=Y",
            "3=Z [*version^:=beta]");
        Assert.Equal(["v0 ", "v1 alpha"], rendition.Versions!.Elements()
            .Select(v => $"{v.Attribute("prev")?.Value} {v.Attribute("ana")?.Value}"));
    }

    [Fact]
    public async Task Render_PreviousStage_FromConfiguration()
    {
        string json = GetConfig().Replace("\"IncludeOperationCode\"",
            "\"TreeBuilder\":{\"HistoryStart\":\"PreviousStage\"}," +
            "\"IncludeOperationCode\"");
        Assert.Equal("<ab n=\"v2\">X<subst><del>b</del><add>Y</add></subst></ab>",
            GetLast(await RenderAsync(json, "x", "ab",
                "1=X [*version^:=alpha]", "2=Y [*version^:=beta]")));
    }

    #region Text
    private const string SCRIPT =
        """{"Target":"Text","Names":["script"],"Attribute":"rend"}""";

    [Fact]
    public async Task Render_Text_OnlyAnnotatedNodes()
    {
        Assert.Equal("<ab n=\"v1\">a<seg rend=\"antiqua\">bc</seg>d</ab>",
            GetLast(await RenderAsync(GetConfig(SCRIPT), "x", "abcd",
                "2x2:" + V + "script=antiqua]")));
    }

    [Fact]
    public async Task Render_Text_AdjacentValuesWithSpacesAreDistinct()
    {
        // values with the same first word must not be merged
        Assert.Equal("<ab n=\"v2\"><seg>a<note>x 1</note></seg>" +
            "<seg>b<note>x 2</note></seg>c</ab>",
            GetLast(await RenderAsync(GetConfig("""
                {"Target":"Text","Names":["note"],
                 "Element":"<note>{value}</note>"}
                """), "x", "abc", "1: [note=\"x 1\"]",
                "2:" + V + "note=\"x 2\"]")));
    }

    [Fact]
    public async Task Render_Text_InsideChanges()
    {
        Assert.Equal("<ab n=\"v2\"><seg rend=\"s\">a</seg><subst>" +
            "<del>b</del><add>X</add></subst><seg rend=\"s\">c</seg></ab>",
            GetLast(await RenderAsync(GetConfig(SCRIPT), "x", "abc",
                "1x3: [script=s]", "2=X" + V + "]")));
    }

    [Fact]
    public async Task Render_Text_UnselectedFeaturesDoNotSplit()
    {
        Assert.Equal("<ab n=\"v2\"><seg rend=\"s\">abc</seg></ab>",
            GetLast(await RenderAsync(GetConfig(SCRIPT), "x", "abc",
                "1x3: [script=s]", "2: [*version^:=alpha other=1]")));
    }

    [Fact]
    public async Task Render_Text_Flag()
    {
        Assert.Equal("<ab n=\"v1\"><seg rend=\"yes\">ab</seg>c</ab>",
            GetLast(await RenderAsync(GetConfig("""
                {"Target":"Text","Names":["flag"],"Attribute":"rend",
                 "FlagValue":"yes"}
                """), "x", "abc", "1x2:" + V + "flag]")));
    }

    [Fact]
    public async Task Render_Text_Source()
    {
        Assert.Equal("<ab n=\"v1\"><seg resp=\"#g1\">a</seg>b</ab>",
            GetLast(await RenderAsync(GetConfig("""
                {"Target":"Text","Names":["source"],"Attribute":"resp",
                 "Value":"#{id}"}
                """), "x", "ab", "1:" + V + "] $g1:hand:1:\"sure\"")));
    }

    [Fact]
    public void GetPipeline_TextWithoutMergeFeature_Throws()
    {
        string config = GetConfig(SCRIPT).Replace(",\"$text\"", "");
        using GveRenderingFactory factory = GveRenderingFactory.Create(config);
        ComponentFactoryException ex = Assert.Throws<ComponentFactoryException>(
            () => factory.GetPipeline("x"));
        Assert.Contains("$text", ex.Message);
    }
    #endregion

    #region Errors
    [Theory]
    [InlineData("""{"Attribute":"a"}""", "Target")]
    [InlineData("""{"Target":"Foo","Attribute":"a"}""", "Foo")]
    [InlineData("""{"Target":"Text"}""", "Element")]
    [InlineData("""{"Target":"Text","Attribute":"a","Element":"<a/>"}""", "Element")]
    [InlineData("""{"Target":"Text","Attribute":"a","Foo":"b"}""", "Foo")]
    [InlineData("""{"Target":"Text","Attribute":"a b"}""", "a b")]
    [InlineData("""{"Target":"Text","Attribute":"no:a"}""", "no:a")]
    [InlineData("""{"Target":"Text","Attribute":"a","Value":"{foo}"}""", "foo")]
    [InlineData("""{"Target":"Text","Attribute":"a","Wrapper":"<a/>"}""", "Wrapper")]
    [InlineData("""{"Target":"Text","Attribute":"a","Names":["a*b"]}""", "a*b")]
    [InlineData("""{"Target":"Text","Attribute":"a","Changes":["Deletion"]}""", "Changes")]
    [InlineData("""{"Target":"Text","Element":"<a>"}""", "<a>")]
    [InlineData("""{"Target":"Text","Element":"<a b='{foo}'/>"}""", "foo")]
    [InlineData("""{"Target":"Text","Element":"<no:a/>"}""", "no:a")]
    [InlineData("""{"Target":"Text","Element":"<a/>","Value":"x"}""", "Value")]
    [InlineData("""
        {"Target":"Change","Element":"<a/>","Changes":["Substitution"]}
        """, "substitutions")]
    public void GetPipeline_InvalidMapping_Throws(string mapping, string message)
    {
        using GveRenderingFactory factory =
            GveRenderingFactory.Create(GetConfig(mapping));
        ComponentFactoryException ex = Assert.Throws<ComponentFactoryException>(
            () => factory.GetPipeline("x"));
        Assert.Contains(message, ex.Message);
        Assert.Contains("m0", ex.Message);
    }

    [Fact]
    public void GetPipeline_MissingMapping_Throws()
    {
        string config = GetConfig(SCRIPT).Replace(
            "\"FeatureMappingKeys\":[\"m0\"]", "\"FeatureMappingKeys\":[\"none\"]");
        using GveRenderingFactory factory = GveRenderingFactory.Create(config);
        Assert.Throws<ComponentFactoryException>(() => factory.GetPipeline("x"));
    }
    #endregion

    /// <summary>
    /// The example of a flavor for the Goethe's Venetian Epigrams, using the
    /// features in the profile of their editor.
    /// </summary>
    [Fact]
    public async Task Render_GveExample_Ok()
    {
        using Stream stream = typeof(GveFeatureMappingTest).Assembly
            .GetManifestResourceStream(
                "Gve.Migration.Test.Assets.GveFlavor.json")!;
        using StreamReader reader = new(stream);
        string json = await reader.ReadToEndAsync(
            TestContext.Current.CancellationToken);

        GveRendition rendition = await RenderAsync(json, "gve", "a red pen",
            "7x3=\"hat\" [*version^:=alpha reason=metrical immediate=1 " +
                "r_hints=horizontal-stroke comment=\"see p. 2\"] $goethe1:hand",
            "3x3: [*version^:=beta script=antiqua] $riemer1:hand");

        Assert.Equal("<mod n=\"v2\" type=\"beta\"><l>a " +
            "<seg rend=\"antiqua\">red</seg> " +
            "<subst source=\"#op-1\">" +
            "<del source=\"#op-1\" hand=\"#goethe1\" cause=\"metrical\" " +
            "instant=\"true\">pen</del>" +
            "<add source=\"#op-1\" hand=\"#goethe1\" cause=\"metrical\" " +
            "instant=\"true\">hat</add></subst></l></mod>",
            GetXml(rendition.Versions!.Descendants(TEI + "mod").First()));
        Assert.Equal("<change xml:id=\"op-1\" type=\"replace\">" +
            "<note type=\"comment\">see p. 2</note>" +
            "<fs type=\"visual\"><f name=\"r_hints\">" +
            "<string>horizontal-stroke</string></f></fs>" +
            "<fs type=\"operation\"><f name=\"version\"><string>alpha</string></f>" +
            "<f name=\"input-version\"><string>v0</string></f>" +
            "<f name=\"output-version\"><string>v1</string></f></fs></change>",
            GetOperation(rendition));
    }
}

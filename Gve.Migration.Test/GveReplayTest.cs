using Fusi.Tools;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Gve.Migration.Test;

/// <summary>
/// Tests for the history of versions got by replaying their operations, and
/// for its rendition.
/// </summary>
public sealed class GveReplayTest
{
    private static readonly XNamespace TEI = "http://www.tei-c.org/ns/1.0";

    private const string LIMERICK =
        "there was an old man with a beard,\n" +
        "who cried: \"It is just as I feared!\n" +
        "four larks and a wren,\n" +
        "two swans and a hen,\n" +
        "all built their nests in my beard!\"";

    private static ChainOperationContext<char> CreateContext(string text)
    {
        ChainOperationContext<char> context = new();
        context.Chain.Reset(TestHelper.GetNodesFrom(text));
        context.LastTag = "v0";
        return context;
    }

    private static (ChainOperationContext<char>, List<CharChainOperation>)
        Execute(string text, params string[] dsl)
    {
        ChainOperationContext<char> context = CreateContext(text);
        List<CharChainOperation> operations = [];
        foreach (string line in dsl)
        {
            CharChainOperation op =
                CharChainOperation.Parse<CharChainOperation>(line);
            op.Id = $"op{operations.Count + 1}";
            op.Execute(context);
            operations.Add(op);
        }
        return (context, operations);
    }

    private static TreeNode<ExportedSegment> Build(
        ChainOperationContext<char> context,
        IList<CharChainOperation> operations, string? tag = null) =>
        new GveTextTreeBuilder
        {
            IncludeDeleted = true,
            VersionTags = tag == null ? null : [tag]
        }.Build(context, operations);

    private static string GetHistory(ChainOperationContext<char> context,
        IList<CharChainOperation> operations, string tag) =>
        GveTextTreeBuilder.GetTreeText(
            Assert.Single(Build(context, operations, tag).Children), true);

    private static TreeNode<ExportedSegment> Merge(
        TreeNode<ExportedSegment> tree, ChainOperationContext<char> context)
    {
        MergeLinearTextTreeFilter filter = new();
        filter.Configure(new MergeLinearTextTreeFilterOptions
        {
            Features =
            [
                OperationFeature.F_TRACE_SEG_OUT,
                OperationFeature.F_TRACE_SEG2_OUT,
                OperationFeature.F_TRACE_DELETED
            ],
            ValueFilters =
            [
                new MergeTextTreeFilterRepOption
                {
                    IsRegex = true,
                    Find = "^([^ ]+).*$",
                    Replace = "$1",
                }
            ]
        });
        return new CompositeTextTreeFilter { Component = filter }
            .Apply(tree, context);
    }

    private static XElement Render(TreeNode<ExportedSegment> tree,
        ChainOperationContext<char> context,
        List<CharChainOperation> operations, bool lines = false)
    {
        GveTeiTextTreeRenderer inner = new();
        inner.Configure(new GveTeiTextTreeRendererOptions
        {
            LineElement = lines ? "tei:l" : null
        });
        GveTeiAppTextTreeRenderer renderer = new() { Component = inner };
        renderer.Configure(new GveTeiAppTextTreeRendererOptions
        {
            PreferredTag = "$last"
        });
        XElement? result = renderer.Render(tree, new GveRendererContext
        {
            OpContext = context,
            Operations = operations
        });
        Assert.NotNull(result);
        return result;
    }

    /// <summary>
    /// Gets the content of the mod element in a compact form, using numbers of
    /// operations rather than source attributes.
    /// </summary>
    private static string GetCompactXml(XElement app)
    {
        StringBuilder sb = new();
        void Append(XNode node)
        {
            if (node is not XElement e)
            {
                sb.Append(((XText)node).Value);
                return;
            }
            string number = e.Attribute("source") is XAttribute a
                ? a.Value["#op-op".Length..] : "";
            sb.Append('<').Append(e.Name.LocalName).Append(number).Append('>');
            foreach (XNode child in e.Nodes()) Append(child);
            sb.Append("</>");
        }
        foreach (XNode node in Assert.Single(
            app.Descendants(TEI + "mod")).Nodes())
        {
            Append(node);
        }
        return sb.ToString();
    }

    private static string Render(string text, string tag, bool lines,
        params string[] dsl)
    {
        var (context, operations) = Execute(text, dsl);
        return GetCompactXml(Render(
            Merge(Build(context, operations, tag), context),
            context, operations, lines));
    }

    #region Pairing
    [Theory]
    [InlineData("v4", "a <del1>red </><add4>nice </><subst2><del2>pen</>" +
        "<add2><subst3><del3>hat</><add3>cat</></></></>")]
    [InlineData("v6", "a <del1>red </><add4><subst5><del5>nice</><add5>cat" +
        "</></> </><add6>is </><subst2><del2>pen</><add2><subst3><del3>hat</>" +
        "<add3><subst5><del5>cat</><add5>nice</></></></></></>")]
    public void Render_Pen_Ok(string tag, string expected)
    {
        Assert.Equal(expected, Render("a red pen", tag, false,
            "3x4-", "7x3=\"hat\"", "10x3=\"cat\"", "13+[\"nice \"",
            "16x4<>13x3", "16+[\"is \""));
    }

    [Fact]
    public void Render_LimerickLines_Ok()
    {
        Assert.Equal("<l>there was an old man with a beard,</>" +
            "<l>who <subst1><del1>cried</><add1>said</></>" +
            ": \"It is just as I feared!</>" +
            // the line ends of deleted verses do not start a new line
            "<l><subst4><del4>four larks and a wren,<lb></></>" +
            "<add4>two <subst5><del5>crows</><add5>owls</></> and a hen,</></></>" +
            "<l><subst4><del4>two <subst2><del2>swans</><add2>crows</></>" +
            " and a hen,<lb></></><add4>four larks and a wren,</></></>" +
            "<l><add3>have </>all built their nests in my beard!\"</>",
            Render(LIMERICK, "v5", true,
                "40x5=\"said\"", "99x5=\"crows\"", "116+[\"have \"",
                "72x23<>95x21", "155x5=\"owls\""));
    }

    [Theory]
    // text added next to a replacement is outside it
    [InlineData("a<add2>X</><subst1><del1>b</><add1>Y</></>c",
        "2=\"Y\"", "4+[\"X\"")]
    [InlineData("a<subst1><del1>b</><add1>Y</></><add2>X</>c",
        "2=\"Y\"", "4+]\"X\"")]
    // text added inside an addition is inside it
    [InlineData("a<add1>X<add2>Z</>Y</>bc", "1+]\"XY\"", "4+]\"Z\"")]
    // a deleted addition
    [InlineData("a<add1><del2>X</></>bc", "1+]\"X\"", "4-")]
    // deleting a text including a previous replacement
    [InlineData("<del2>a<subst1><del1>b</><add1>Y</></></>c",
        "2=\"Y\"", "1x2-")]
    // partial overlap: the last deletion is split
    [InlineData("a<subst1><del1>b</><add1><del2>Y</></></><del2>c</>",
        "2=\"Y\"", "4x2-")]
    // partial overlap: the last substitution is split
    [InlineData("a<subst1><del1>b</><add1>X<del2>Y</></></>" +
        "<subst2><del2>c</><add2>Z</></>", "2=\"XY\"", "5x2=\"Z\"")]
    // swaps, whatever the order of the swapped segments
    [InlineData("<subst1><del1>a</><add1>c</></>b<subst1><del1>c</><add1>a</></>",
        "1<>3")]
    [InlineData("<subst1><del1>a</><add1>c</></>b<subst1><del1>c</><add1>a</></>",
        "3<>1")]
    [InlineData("<subst1><del1>a</><add1>b</></><subst1><del1>b</><add1>a</></>c",
        "1<>2")]
    // a move is never a substitution
    [InlineData("<del1>a</>bc<add1>a</>", "1>]3")]
    [InlineData("<add1>c</><del1>a</>b<del1>c</>", "3>[1", "1-")]
    public void Render_Abc_Ok(string expected, params string[] dsl)
    {
        // the last case deletes with another operation
        if (dsl.Length == 2 && dsl[1] == "1-")
            expected = expected.Replace("<del1>a", "<del2>a");
        Assert.Equal(expected, Render("abc", $"v{dsl.Length}", false, dsl));
    }

    [Fact]
    public void Render_Annotation_NotInserted()
    {
        Assert.Equal("a<add1>X</>bc",
            Render("abc", "v2", false, "1+]\"X\"", "1x3: [note=\"n\"]"));
    }

    [Fact]
    public void Render_OperationIdPrefixOfAnother_Ok()
    {
        // op1 and op10
        List<string> dsl = [.. Enumerable.Range(1, 9).Select(n => $"{n}=\"X\"")];
        dsl.Add("11=\"Y\"");
        string xml = Render("abcdefghij", "v10", false, [.. dsl]);
        Assert.StartsWith("<subst1><del1>a</><add1><subst10><del10>X</>" +
            "<add10>Y</></></></><subst2>", xml);
    }
    #endregion

    #region TEI
    [Theory]
    [InlineData("$last", "v3", "v1", "v2")]
    [InlineData("$first", "v1", "v2", "v3")]
    [InlineData("v2", "v2", "v1", "v3")]
    [InlineData("v9", null, "v1", "v2", "v3")]
    [InlineData(null, null, "v1", "v2", "v3")]
    public void Render_Preferred_LemIsFirstAndUnique(string? preferred,
        string? lem, params string[] rdg)
    {
        var (context, operations) = Execute("abc",
            "1=\"X\"", "2=\"Y\"", "3=\"Z\"");
        TreeNode<ExportedSegment> multi = new GveTextTreeBuilder
        {
            IncludeDeleted = true,
            VersionTags = ["v1", "v2", "v3"]
        }.Build(context, operations);
        GveTeiAppTextTreeRenderer renderer = new()
        {
            Component = new GveTeiTextTreeRenderer()
        };
        renderer.Configure(new GveTeiAppTextTreeRendererOptions
        {
            PreferredTag = preferred
        });

        XElement? app = renderer.Render(multi, new GveRendererContext
        {
            OpContext = context,
            Operations = operations
        });

        Assert.NotNull(app);
        List<string> expected = [.. rdg.Select(t => "rdg " + t)];
        if (lem != null) expected.Insert(0, "lem " + lem);
        Assert.Equal(expected, app.Elements().Select(e =>
            $"{e.Name.LocalName} {e.Element(TEI + "mod")!.Attribute("n")!.Value}"));
    }

    [Fact]
    public void RenderOperations_Ok()
    {
        var (_, operations) = Execute("abc", "1=\"X\"", "2>]3");
        // an ID which is not valid in XML
        operations[1].Id = "7 a";

        XElement? list = new GveOperationListRenderer().Render(operations);

        Assert.NotNull(list);
        Assert.Equal(TEI + "listChange", list.Name);
        List<XElement> changes = [.. list.Elements(TEI + "change")];
        Assert.Equal(["op-op1", "op-7_x0020_a"],
            changes.Select(c => c.Attribute(XNamespace.Xml + "id")!.Value));
        Assert.Equal(["replace", "moveAfter"],
            changes.Select(c => c.Attribute("type")!.Value));
        Assert.Equal(operations.Select(o => o.ToString()),
            changes.Select(c => c.Element(TEI + "code")!.Value));
    }

    [Fact]
    public void RenderOperations_None_Null()
    {
        Assert.Null(new GveOperationListRenderer().Render([]));
    }

    [Fact]
    public void Render_Source_PointsToOperation()
    {
        var (context, operations) = Execute("abc",
            "1=\"X\"", "2-", "3+]\"Z\"", "3<>5");

        XElement app = Render(Build(context, operations, "v4"),
            context, operations);
        HashSet<string> ids = [.. new GveOperationListRenderer()
            .Render(operations)!.Elements().Select(
                c => "#" + c.Attribute(XNamespace.Xml + "id")!.Value)];

        Assert.Equal(ids, [.. app.Descendants().Attributes("source")
            .Select(a => a.Value)]);
    }
    #endregion

    #region Branching
    [Theory]
    [InlineData("v1", "a{b}cdef")]
    [InlineData("v2", "abcd{e}Yf")]
    [InlineData("v3", "a{b}cde{f}Z")]
    public void Build_Branches_OnlyAncestors(string tag, string expected)
    {
        var (context, operations) = Execute("abcdef",
            "(v0:v1) 2-", "(v0:v2) 5=\"Y\"", "(v1:v3) 6=\"Z\"");
        Assert.Equal(expected, GetHistory(context, operations, tag));
    }

    [Fact]
    public void Build_Branches_NoFeaturesFromOthers()
    {
        var (context, operations) = Execute("abcdef",
            "(v0:v1) 2x2>]5", "(v0:v2) 6=\"Y\"");

        TreeNode<ExportedSegment> tree = Build(context, operations, "v2");

        bool found = false;
        tree.Traverse(n =>
        {
            found |= n.Data?.Features?.Any(f =>
                f.Name == OperationFeature.F_TRACE_SEG_OUT
                && f.Value!.StartsWith("op1 ")) == true;
            return true;
        });
        Assert.False(found);
        Assert.Equal("abcde{f}Y", GetHistory(context, operations, "v2"));
    }

    private static IEnumerable<string> GetNodes(TreeNode<ExportedSegment> tree)
        => GetSegments(tree).Select(s => $"{s.SourceId} {s.Text}: "
            + string.Join("; ", s.Features?.Select(f => $"{f.Name}={f.Value}")
                ?? []));

    [Fact]
    public void Build_NoTraceFeatures_SameMarks()
    {
        // delete, replace, add, move, swap, annotate
        string[] dsl = ["1-", "2=\"XY\"", "5+[\"Z\"", "3>]6", "4x2<>@1",
            "6: [note=\"n\"]"];
        ChainOperationContext<char> context = CreateContext("abcdefg");
        List<CharChainOperation> operations = [];
        foreach (string line in dsl)
        {
            CharChainOperation op =
                CharChainOperation.Parse<CharChainOperation>(line);
            op.Id = $"op{operations.Count + 1}";
            op.NoTraceFeatures = true;
            op.Execute(context);
            operations.Add(op);
        }
        var (context2, operations2) = Execute("abcdefg", dsl);

        IList<TreeNode<ExportedSegment>> trees =
            [.. Build(context, operations).Children];
        IList<TreeNode<ExportedSegment>> trees2 =
            [.. Build(context2, operations2).Children];

        Assert.Equal(dsl.Length + 1, trees.Count);
        Assert.Equal(trees2.SelectMany(GetNodes), trees.SelectMany(GetNodes));
        Assert.Equal(["op1", "op2", "op4", "op5"],
            GetSegments(trees[^1])
                .Select(s => GetId(s, OperationFeature.F_TRACE_DELETED))
                .OfType<string>().Distinct().Order());
    }

    [Fact]
    public void Build_Marks_HaveTraceFeatureFormat()
    {
        // abcde -> decab
        var (context, operations) = Execute("abcde", "1x2<>4x2");

        Assert.Equal(
        [
            "1 a: $del=op1 v0:v1 1", "2 b: $del=op1 v0:v1 2",
            "4 d: $seg-out=op1 v0:v1 1", "5 e: $seg-out=op1 v0:v1 2",
            "3 c: ",
            "4 d: $del=op1 v0:v1 1", "5 e: $del=op1 v0:v1 2",
            "1 a: $seg2-out=op1 v0:v1 1", "2 b: $seg2-out=op1 v0:v1 2"
        ], GetNodes(Assert.Single(Build(context, operations, "v1").Children)));
    }

    [Fact]
    public void Build_FeatureNames_OnlyForOtherFeatures()
    {
        var (context, operations) = Execute("abc",
            "2=\"X\" [note=\"n\" log=\"l\"]", "3-");

        TreeNode<ExportedSegment> tree = new GveTextTreeBuilder
        {
            FeatureNames = ["note"],
            IncludeDeleted = true,
            VersionTags = ["v2"]
        }.Build(context, operations);

        // the anchors of the deletion are not included
        Assert.Equal(
        [
            "1 a: ", "2 b: $del=op1 v0:v1 1",
            "4 X: $seg-out=op1 v0:v1 1; note=n", "3 c: $del=op2 v1:v2 1"
        ], GetNodes(Assert.Single(tree.Children)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Random_NoTraceFeatures_SameTrees(bool branching)
    {
        for (int seed = 0; seed < 400; seed++)
        {
            var (_, context, operations) =
                GetRandomHistory(new Random(seed), branching);
            var (_, context2, operations2) =
                GetRandomHistory(new Random(seed), branching, true);

            Assert.DoesNotContain(context2.NodeFeatures.SelectMany(p => p.Value),
                f => f.Name.StartsWith("$seg"));
            Assert.Equal(
                Build(context, operations).Children.SelectMany(GetNodes),
                Build(context2, operations2).Children.SelectMany(GetNodes));
        }
    }
    #endregion

    #region Stages
    private static IEnumerable<string> GetStages(params string[] dsl)
    {
        var (context, operations) = Execute("abc", dsl);
        return new GveTextTreeBuilder
        {
            StagedOnly = true,
            IncludeDeleted = true,
        }.Build(context, operations).Children.Select(c => string.Join(" ",
            c.Data!.Features!.Select(f => f.Value)) + " "
                + GveTextTreeBuilder.GetTreeText(c, true));
    }

    [Theory]
    // short-lived or not, global or not: only the operation matters
    [InlineData("*version^:=")]
    [InlineData("*version:=")]
    [InlineData("*version=")]
    [InlineData("version=")]
    public void Build_Stages_OnlyMarkedOperations(string feature)
    {
        Assert.Equal(["v2 A {a}X{b}Yc", "v4 B {a}X{b}Y{c}ZQ"], GetStages(
            "1=X", $"2=Y [{feature}A]", "3=Z", $"6+]Q [{feature}B]", "7-"));
    }

    [Fact]
    public void Build_StageWithoutName_Included()
    {
        Assert.Equal(["v1  {a}bc"], GetStages("1- [*version^]", "2-"));
    }

    [Fact]
    public void Build_EmptiedStage_Included()
    {
        Assert.Equal(["v1 A {abc}", "v2 B {abc}"], GetStages(
            "1x3- [*version^:=A]", "(v0:v2) 1x3- [*version^:=B]"));
    }

    private static IEnumerable<string> GetHistories(GveHistoryStart start,
        bool stagedOnly, params string[] dsl)
    {
        var (context, operations) = Execute("abc", dsl);
        return new GveTextTreeBuilder
        {
            StagedOnly = stagedOnly,
            IncludeDeleted = true,
            HistoryStart = start
        }.Build(context, operations).Children.Select(c =>
            c.Data!.Features![0].Value + " "
            + GveTextTreeBuilder.GetTreeText(c, true));
    }

    [Theory]
    [InlineData(GveHistoryStart.BaseText,
        "v2 {a}X{b}Yc", "v4 {a}{X}W{b}Y{c}Z")]
    [InlineData(GveHistoryStart.PreviousStage,
        "v2 {a}X{b}Yc", "v4 {X}WY{c}Z")]
    public void Build_HistoryStart_Ok(GveHistoryStart start,
        params string[] expected)
    {
        Assert.Equal(expected, GetHistories(start, true,
            "1=X", "2=Y [*version^:=A]", "3=Z", "4=W [*version^:=B]"));
    }

    [Fact]
    public void Build_PreviousStage_IsThatOfItsBranch()
    {
        // v3 derives from v1 rather than from v2; v4 from the base text
        Assert.Equal(["v1 {a}bc", "v2 {b}c", "v3 b{c}Z", "v4 ab{c}"],
            GetHistories(GveHistoryStart.PreviousStage, true,
            "(v0:v1) 1- [*version^:=A]", "(v1:v2) 2- [*version^:=B]",
            "(v1:v3) 3=Z [*version^:=C]", "(v0:v4) 3- [*version^:=D]"));
    }

    [Fact]
    public void Build_PreviousStage_NotStagedVersions()
    {
        Assert.Equal(["v0 abc", "v1 {a}bc", "v2 {b}c", "v3 {b}{c}"],
            GetHistories(GveHistoryStart.PreviousStage, false,
            "1- [*version^:=A]", "2-", "3-"));
    }

    [Fact]
    public void Build_StageInPlace_Throws()
    {
        var (context, operations) = Execute("abcdef",
            "(v0:v1) 2=\"X\"", "(v1:v1) 4=\"Y\"");
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => Build(context, operations));
        Assert.Contains("v1", ex.Message);
    }
    #endregion

    #region Random
    private static string? GetId(ExportedSegment segment, string name)
    {
        string? value = segment.Features?.Find(f => f.Name == name)?.Value;
        return value?[..value.IndexOf(' ')];
    }

    private static List<ExportedSegment> GetSegments(
        TreeNode<ExportedSegment> tree)
    {
        List<ExportedSegment> segments = [];
        for (TreeNode<ExportedSegment>? n = tree.FirstChild; n != null;
            n = n.FirstChild)
        {
            segments.Add(n.Data!);
        }
        return segments;
    }

    private static string? GetInsertionId(ExportedSegment segment) =>
        GetId(segment, OperationFeature.F_TRACE_SEG_OUT)
        ?? GetId(segment, OperationFeature.F_TRACE_SEG2_OUT);

    private static string GetLive(TreeNode<ExportedSegment> tree) =>
        string.Concat(GetSegments(tree)
            .Where(s => GetId(s, OperationFeature.F_TRACE_DELETED) == null)
            .Select(s => s.Text));

    private static string? GetRandomDsl(Random random, List<int> ids, int n)
    {
        int count = ids.Count;
        int start = random.Next(count);
        int run = random.Next(1, Math.Min(3, count - start) + 1);
        string text = new((char)('A' + n), random.Next(1, 4));
        string at = $"{ids[start]}x{run}";

        switch (random.Next(9))
        {
            case 0: return $"{at}-";
            case 1: return $"{at}=\"{text}\"";
            case 2: return $"{at}=\"{text}\n\"";
            case 3: return $"{ids[start]}+[\"{text}\"";
            case 4: return $"{ids[start]}+]\"{text}\"";
            case 5:
                List<int> others = [.. ids.Where(
                    (_, i) => i < start || i >= start + run)];
                if (others.Count == 0) return null;
                return at + (random.Next(2) == 0 ? ">[" : ">]")
                    + others[random.Next(others.Count)];
            case 6: return $"{at}: [note=\"n{n}\"]";
            case 7:
                // the second segment of a swap can be specified by index
                if (start + run >= count) return null;
                return $"{at}<>@{random.Next(start + run, count)}";
            default:
                if (start + run >= count) return null;
                int start2 = random.Next(start + run, count);
                int run2 = random.Next(1, Math.Min(3, count - start2) + 1);
                string at2 = $"{ids[start2]}x{run2}";
                return random.Next(2) == 0 ? $"{at}<>{at2}" : $"{at2}<>{at}";
        }
    }

    private static (string, ChainOperationContext<char>,
        List<CharChainOperation>) GetRandomHistory(Random random,
        bool branching, bool noTraceFeatures = false)
    {
        string text = "abcd\nefgh\nijkl"[..random.Next(5, 15)];
        ChainOperationContext<char> context = CreateContext(text);
        List<CharChainOperation> operations = [];
        for (int n = 0; n < 7; n++)
        {
            IList<string> tags = context.Chain.GetDistinctTags();
            string tag = branching
                ? tags[random.Next(tags.Count)] : context.LastTag;
            List<int> ids = [.. context.Chain.GetTagNodes(tag)
                .Select(node => node.Id)];
            if (ids.Count < 4) continue;
            string? dsl = GetRandomDsl(random, ids, n);
            if (dsl == null) continue;

            CharChainOperation op =
                CharChainOperation.Parse<CharChainOperation>(dsl);
            op.Id = $"op{operations.Count + 1}";
            op.InputTag = tag;
            op.NoTraceFeatures = noTraceFeatures;
            op.Execute(context);
            operations.Add(op);
        }
        return (text, context, operations);
    }

    private static HashSet<string> GetAncestorIds(
        ChainOperationContext<char> context, string tag,
        Func<OperationType, bool> filter)
    {
        HashSet<string> ids = [];
        while (tag != "v0")
        {
            ChainOperationContextStep step =
                context.Steps.Single(s => s.OutputTag == tag);
            if (filter(step.Operation.Type)) ids.Add(step.Operation.Id);
            tag = step.InputTag;
        }
        return ids;
    }

    private static string GetTextOutside(XElement root, string name) =>
        string.Concat(root.DescendantNodes().OfType<XText>()
            .Where(t => !t.Ancestors(TEI + name).Any())
            .Select(t => t.Value));

    private static void AssertRendition(XElement app, string text,
        string version, List<ExportedSegment> segments)
    {
        // skip the newlines between versions
        app = Assert.Single(app.Descendants(TEI + "mod"));

        Assert.Equal(version, GetTextOutside(app, "del"));
        Assert.Equal(text, GetTextOutside(app, "add"));

        // each character is inside the elements of its own operations
        static bool HasAncestor(XText t, string name, string id) =>
            t.Ancestors(TEI + name).Any(
                e => e.Attribute("source")!.Value == "#op-" + id);
        List<(char C, XText Node)> chars = [.. app.DescendantNodes()
            .OfType<XText>().SelectMany(t => t.Value.Select(c => (c, t)))];
        string all = string.Concat(chars.Select(c => c.C));
        List<(char C, ExportedSegment Segment)> expected = [.. segments
            .SelectMany(s => s.Text!.Select(c => (c, s)))
            .Where(p => all.Contains('\n') || p.c != '\n')];
        Assert.Equal(string.Concat(expected.Select(e => e.C)), all);
        for (int i = 0; i < chars.Count; i++)
        {
            string? del = GetId(expected[i].Segment,
                OperationFeature.F_TRACE_DELETED);
            if (del != null) Assert.True(HasAncestor(chars[i].Node, "del", del));
            string? ins = GetInsertionId(expected[i].Segment);
            if (ins != null) Assert.True(HasAncestor(chars[i].Node, "add", ins));
        }

        // each deletion has some text deleted by its operation. When it is
        // split by lines, a line might have only text deleted before it
        foreach (XElement del in app.Descendants(TEI + "del")
            .Where(_ => !app.Descendants(TEI + "l").Any()))
        {
            Assert.Contains(Enumerable.Range(0, chars.Count), i =>
                chars[i].Node.Ancestors().Contains(del) &&
                del.Attribute("source")!.Value == "#op-" + GetId(
                    expected[i].Segment, OperationFeature.F_TRACE_DELETED));
        }

        // no element is empty, except for lines
        Assert.DoesNotContain(app.Descendants(),
            e => e.Value.Length == 0
                && (e.Name.LocalName is "del" or "add" or "subst")
                && !e.Descendants(TEI + "lb").Any());

        // each substitution has a deletion and an insertion of its operation
        foreach (XElement subst in app.Descendants(TEI + "subst"))
        {
            // TEI does not allow other elements nor text here
            Assert.All(subst.Nodes(), n => Assert.True(n is XElement e
                && (e.Name.LocalName is "del" or "add")));
            List<XElement> children = [.. subst.Elements().Where(
                e => e.Attribute("source")!.Value
                    == subst.Attribute("source")!.Value)];
            Assert.Equal(["del", "add"],
                children.Select(c => c.Name.LocalName));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Random_HistoryAndRendition_Ok(bool branching)
    {
        Random random = new(20270101);
        for (int n = 0; n < 400; n++)
        {
            var (text, context, operations) =
                GetRandomHistory(random, branching);

            foreach (TreeNode<ExportedSegment> tree in
                Build(context, operations).Children)
            {
                string tag = tree.Data!.Features!.First(f => f.Name ==
                    CompositeTextTreeFilter.F_SUBTREE_ID).Value!;
                string version = TestHelper.GetVersionString(
                    context.Chain.GetTagNodes(tag));
                List<ExportedSegment> segments = GetSegments(tree);

                // both the version and the base text can be got from history
                Assert.Equal(version, GetLive(tree));
                Assert.Equal(text, string.Concat(segments
                    .Where(s => GetInsertionId(s) == null)
                    .Select(s => s.Text)));

                // all the ancestor operations are there, and no other one
                Assert.Equal(GetAncestorIds(context, tag, t => t is not
                        (OperationType.AddBefore or OperationType.AddAfter
                        or OperationType.Annotate)),
                    [.. segments.Select(s => GetId(s,
                        OperationFeature.F_TRACE_DELETED)!)
                        .Where(id => id != null)]);
                Assert.Equal(GetAncestorIds(context, tag,
                        t => t is not
                        (OperationType.Delete or OperationType.Annotate)),
                    [.. segments.Select(s => GetInsertionId(s)!)
                        .Where(id => id != null)]);

                // merging segments does not affect the result
                TreeNode<ExportedSegment> single =
                    Build(context, operations, tag);
                XElement app = Render(single, context, operations);
                AssertRendition(app, text, version, segments);
                TreeNode<ExportedSegment> merged = Merge(single, context);
                Assert.Equal(app.ToString(SaveOptions.DisableFormatting),
                    Render(merged, context, operations)
                    .ToString(SaveOptions.DisableFormatting));

                // by lines
                XElement byLines = Render(merged, context, operations, true);
                AssertRendition(byLines,
                    text.Replace("\n", ""), version.Replace("\n", ""),
                    segments);
                Assert.Equal(version.Split('\n'), byLines.Descendants(TEI + "l")
                    .Select(l => GetTextOutside(l, "del")));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Random_PreviousStage_Ok(bool branching)
    {
        Random random = new(20270101);
        for (int n = 0; n < 400; n++)
        {
            var (_, context, operations) = GetRandomHistory(random, branching);
            foreach (CharChainOperation op in operations
                .Where(_ => random.Next(3) == 0))
            {
                op.Features.Add(OperationFeature.Parse($"*version^:={op.Id}"));
            }

            foreach (TreeNode<ExportedSegment> tree in new GveTextTreeBuilder
            {
                IncludeDeleted = true,
                HistoryStart = GveHistoryStart.PreviousStage
            }.Build(context, operations).Children)
            {
                string tag = tree.Data!.Features!.First(f => f.Name ==
                    CompositeTextTreeFilter.F_SUBTREE_ID).Value!;
                IList<ChainOperationContextStep> steps =
                    GveTextTreeBuilder.GetStageSteps(context, tag);
                string start = steps.Count == 0 ? tag : steps[0].InputTag;

                // the text before all the changes is that of previous stage
                List<ExportedSegment> segments = GetSegments(tree);
                string startText = TestHelper.GetVersionString(
                    context.Chain.GetTagNodes(start));
                string version = TestHelper.GetVersionString(
                    context.Chain.GetTagNodes(tag));
                Assert.Equal(startText, string.Concat(segments
                    .Where(s => GetInsertionId(s) == null)
                    .Select(s => s.Text)));
                Assert.Equal(version, GetLive(tree));

                // only the operations past it are there
                HashSet<string> ids = [.. steps.Select(s => s.Operation.Id)];
                Assert.All(segments, s => Assert.True(
                    (GetId(s, OperationFeature.F_TRACE_DELETED) is not string d
                        || ids.Contains(d))
                    && (GetInsertionId(s) is not string i || ids.Contains(i))));

                TreeNode<ExportedSegment> single = new();
                single.AddChild(tree);
                AssertRendition(Render(single, context, operations),
                    startText, version, segments);
            }
        }
    }
    #endregion
}

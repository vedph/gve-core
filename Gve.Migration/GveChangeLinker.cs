using Fusi.Tools;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Core.Text;
using Proteus.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Adds explicit links between the elements representing the same change in
/// the rendered content of a version. All the links are added at the end of
/// the content:
/// <list type="bullet">
/// <item><c>substJoin</c> lists the deletions and additions made by an
/// operation, when they are not already joined by a single element;</item>
/// <item><c>listTranspose</c> has a <c>transpose</c> for each swap, pointing
/// to the swapped segments at their original places, in the order they have
/// after the swap.</item>
/// </list>
/// </summary>
internal sealed class GveChangeLinker
{
    private static readonly XName XML_ID = XNamespace.Xml + "id";

    private readonly GveTeiTextTreeRendererOptions _options;
    private readonly GveRendererContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="GveChangeLinker"/> class.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="context">The context.</param>
    public GveChangeLinker(GveTeiTextTreeRendererOptions options,
        GveRendererContext context)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(context);

        _options = options;
        _context = context;
    }

    /// <summary>
    /// Gets the index of the first node added by the specified operation.
    /// </summary>
    private static int GetFirstAddedIndex(
        IList<TreeNode<ExportedSegment>> nodes, string operationId)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            StringPair? mark = nodes[i].Data?.Features?.Find(
                f => f.Name is OperationFeature.F_TRACE_SEG_OUT
                    or OperationFeature.F_TRACE_SEG2_OUT);
            if (mark?.Value?.Split(' ')[0] == operationId) return i;
        }
        return -1;
    }

    /// <summary>
    /// Gets the deletions of a swap in the order their segments have after it.
    /// </summary>
    /// <returns>Deletions, or an empty list if any of the two segments has
    /// no deletion.</returns>
    private static List<XElement> GetTransposed(
        IList<TreeNode<ExportedSegment>> nodes, string operationId,
        IList<XElement> elements)
    {
        // a swap is deletion 1, addition 1, deletion 2, addition 2; so, the
        // first addition is between the segments. This is got from nodes
        // because an added line end might have no element
        int middle = GetFirstAddedIndex(nodes, operationId);
        ILookup<bool, XElement> deletions = elements
            .Where(e => GetChange(e).Type == GveChangeType.Deletion)
            .ToLookup(e => GetChange(e).Start < middle);

        return deletions[true].Any() && deletions[false].Any()
            ? [.. deletions[false], .. deletions[true]] : [];
    }

    private static GveChange GetChange(XElement element) =>
        element.Annotation<GveChange>()!;

    /// <summary>
    /// Checks whether all the elements are the children of a single element
    /// representing a substitution.
    /// </summary>
    private static bool IsSubstitution(IList<XElement> elements)
    {
        XElement? parent = elements[0].Parent;
        GveChange? change = parent?.Annotation<GveChange>();
        return change?.Type == GveChangeType.Substitution
            && change.OperationId == GetChange(elements[0]).OperationId
            && elements.All(e => e.Parent == parent);
    }

    private XElement CreateLink(string name, string operationId)
    {
        XElement element = new(NamespaceOptions.TEI + name);
        if (!string.IsNullOrEmpty(_options.SourceAttribute))
        {
            element.SetAttributeValue(_options.SourceAttribute,
                "#" + GveOperationListRenderer.GetXmlId(
                    operationId, _context.OperationIdPrefix));
        }
        return element;
    }

    /// <summary>
    /// Adds the links to the specified content.
    /// </summary>
    /// <param name="content">The rendered content, where the elements for
    /// changes are annotated with them.</param>
    /// <param name="nodes">The rendered nodes.</param>
    /// <param name="tag">The version tag, used to build unique IDs.</param>
    /// <exception cref="ArgumentNullException">content or nodes</exception>
    public void Link(XElement content, IList<TreeNode<ExportedSegment>> nodes,
        string? tag)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(nodes);

        if (!_options.JoinChanges && !_options.ListTranspositions) return;

        HashSet<string> swapIds = [.. (_context.Operations ?? [])
            .Where(o => o.Type == OperationType.Swap).Select(o => o.Id)];

        List<(XElement Link, IList<XElement> Targets)> joins = [];
        List<(XElement Link, IList<XElement> Targets)> transpositions = [];

        foreach (IGrouping<string, XElement> group in content.Descendants()
            .Where(e => e.Annotation<GveChange>()?.Type is
                GveChangeType.Deletion or GveChangeType.Insertion)
            .GroupBy(e => GetChange(e).OperationId)
            .OrderBy(g => GetChange(g.First()).Order))
        {
            List<XElement> elements = [.. group];

            if (_options.JoinChanges && elements.Count > 1
                && !IsSubstitution(elements))
            {
                joins.Add((CreateLink("substJoin", group.Key), elements));
            }
            if (_options.ListTranspositions && swapIds.Contains(group.Key))
            {
                List<XElement> transposed =
                    GetTransposed(nodes, group.Key, elements);
                if (transposed.Count > 0)
                {
                    transpositions.Add(
                        (CreateLink("transpose", group.Key), transposed));
                }
            }
        }

        // add an ID to the linked elements only, in their order
        HashSet<XElement> linked = [.. joins.Concat(transpositions)
            .SelectMany(l => l.Targets)];
        string prefix = _options.ChangeIdPrefix
            + (string.IsNullOrEmpty(tag)
                ? "" : XmlConvert.EncodeLocalName(tag) + "-");
        int n = 0;
        foreach (XElement element in content.Descendants()
            .Where(linked.Contains))
        {
            n++;
            // the ID might have been set by a feature mapping
            if (element.Attribute(XML_ID) == null)
                element.SetAttributeValue(XML_ID, $"{prefix}{n}");
        }

        foreach ((XElement link, IList<XElement> targets) in joins)
        {
            link.SetAttributeValue("target", string.Join(" ",
                targets.Select(GetPointer)));
            content.Add(link);
        }
        if (transpositions.Count == 0) return;

        XElement list = new(NamespaceOptions.TEI + "listTranspose");
        foreach ((XElement link, IList<XElement> targets) in transpositions)
        {
            link.Add(targets.Select(t => new XElement(
                NamespaceOptions.TEI + "ptr",
                new XAttribute("target", GetPointer(t)))));
            list.Add(link);
        }
        content.Add(list);
    }

    private static string GetPointer(XElement element) =>
        "#" + element.Attribute(XML_ID)!.Value;
}

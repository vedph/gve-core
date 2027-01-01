using Fusi.Tools;
using Fusi.Tools.Configuration;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Core.Text;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// TEI renderer for the linear tree of a single text version, with the changes
/// which led to it. By default these are represented by <c>add</c>, <c>del</c>,
/// and <c>subst</c> elements, each pointing to the operation which made the
/// change.
/// <para>This renders only the content of a version, inside an element named
/// <see cref="CONTENT_NAME"/> to be replaced. A composite renderer is in charge
/// of arranging the contents of all the versions, according to the desired
/// structure.</para>
/// <para>Tag: <c>text-tree-renderer.gve-tei</c>.</para>
/// </summary>
/// <seealso cref="TextTreeRenderer{THandledType}" />
[Tag("text-tree-renderer.gve-tei")]
public sealed class GveTeiTextTreeRenderer : TextTreeRenderer<XElement>,
    IConfigurable<GveTeiTextTreeRendererOptions>
{
    /// <summary>
    /// The name of the element returned by this renderer. This is just
    /// a container for the version's content.
    /// </summary>
    public const string CONTENT_NAME = "content";

    private sealed record TextFeatures(string Key, IList<StringPair> Features);

    private GveTeiTextTreeRendererOptions _options = new();

    /// <summary>
    /// Configures this renderer with the specified options.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">options</exception>
    /// <exception cref="ArgumentException">invalid options</exception>
    public void Configure(GveTeiTextTreeRendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrEmpty(options.AddElement) ||
            string.IsNullOrEmpty(options.DelElement) ||
            string.IsNullOrEmpty(options.TextElement))
        {
            throw new ArgumentException("The names of the elements for " +
                "added, deleted, and annotated text are required", nameof(options));
        }
        GveNamespaceHelper.CheckNames(options, options.AddElement,
            options.DelElement, options.SubstElement, options.LineElement,
            options.LineBreakElement, options.TextElement);
        try
        {
            XmlConvert.VerifyNCName(options.ChangeIdPrefix + "1");
        }
        catch (XmlException ex)
        {
            throw new ArgumentException("Invalid prefix for XML IDs \"" +
                options.ChangeIdPrefix + "\"", nameof(options), ex);
        }
        _options = options;
    }

    /// <summary>
    /// Build the comment for the specified node. This is used to add a comment
    /// to the output with information about the node being processed.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The comment.</returns>
    private static string BuildComment(TreeNode<ExportedSegment> node)
    {
        (int y, int x) = node.GetYX();

        StringBuilder sb = new();
        if (node.IsExpanded) sb.Append("\u2bc6 ");
        else if (node.HasChildren) sb.Append("\u2bc8 ");
        else sb.Append("\u25a0 ");

        sb.Append('[').Append(y).Append('.').Append(x).Append(']');

        if (!string.IsNullOrEmpty(node.Label))
            sb.Append(' ').Append(DumpHelper.MapNonPrintables(node.Label));

        if (!string.IsNullOrEmpty(node.Id)) sb.Append(" #").Append(node.Id);

        return sb.ToString();
    }

    private XName GetElementName(GveChangeType type) =>
        _options.ResolvePrefixedName(type switch
        {
            GveChangeType.Deletion => _options.DelElement,
            GveChangeType.Insertion => _options.AddElement,
            _ => _options.SubstElement!
        });

    private static bool IsDeleted(TreeNode<ExportedSegment> node) =>
        node.Data?.HasFeature(OperationFeature.F_TRACE_DELETED) == true;

    /// <summary>
    /// Gets the segments in the specified branch.
    /// </summary>
    /// <param name="node">The first node of the branch.</param>
    /// <param name="splitLines">True to put each line end which was not
    /// deleted in its own segment.</param>
    /// <exception cref="InvalidOperationException">line ends were removed from
    /// the text</exception>
    private static List<TreeNode<ExportedSegment>> GetSegments(
        TreeNode<ExportedSegment>? node, bool splitLines)
    {
        List<TreeNode<ExportedSegment>> nodes = [];
        for (; node != null; node = node.FirstChild)
        {
            if (node.Data?.HasFeature(ExportedSegment.F_EOL_TAIL) == true)
            {
                throw new InvalidOperationException("Filters replacing line " +
                    "ends cannot be used here, because they do not tell which " +
                    "of them were deleted: just set the line element in the " +
                    "options of the renderer");
            }

            string? text = node.Data?.Text;
            if (!splitLines || text == null || text.Length < 2
                || !text.Contains('\n') || IsDeleted(node))
            {
                nodes.Add(node);
                continue;
            }

            int start = 0;
            while (start < text.Length)
            {
                int end = text.IndexOf('\n', start);
                if (end == start) end++;
                else if (end == -1) end = text.Length;

                ExportedSegment data = node.Data!.Clone();
                data.Text = text[start..end];
                nodes.Add(new TreeNode<ExportedSegment>(data));
                start = end;
            }
        }
        return nodes;
    }

    /// <summary>
    /// Gets the element to add a text with features to. This is the last child
    /// of the parent element when it has the same features, because a text
    /// might have been split for other reasons; else it is a new element.
    /// </summary>
    private XElement GetTextElement(XElement parent, string key,
        IList<StringPair> features)
    {
        if (parent.LastNode is XElement last
            && last.Annotation<TextFeatures>()?.Key == key)
        {
            return last;
        }
        XElement element = new(
            _options.ResolvePrefixedName(_options.TextElement));
        element.AddAnnotation(new TextFeatures(key, features));
        parent.Add(element);
        return element;
    }

    /// <summary>
    /// Adds text to the specified element, replacing each end of line with
    /// the line break element if any.
    /// </summary>
    private void AddText(XElement target, string text)
    {
        // when lines are elements, the only line ends found here are deleted
        string? breakName = string.IsNullOrEmpty(_options.LineBreakElement)
            && !string.IsNullOrEmpty(_options.LineElement)
            ? "tei:lb" : _options.LineBreakElement;
        if (string.IsNullOrEmpty(breakName))
        {
            target.Add(text);
            return;
        }

        XName name = _options.ResolvePrefixedName(breakName);
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) target.Add(new XElement(name));
            if (lines[i].Length > 0) target.Add(lines[i]);
        }
    }

    /// <summary>
    /// Removes all the substitution elements which do not include both the
    /// deletion and the insertion of the same operation, keeping their
    /// content. This happens when a substitution was split, either because it
    /// partially overlaps with another change, or because it includes the end
    /// of a line.
    /// </summary>
    /// <param name="root">The root element.</param>
    private static void UnwrapIncompleteSubst(XElement root)
    {
        foreach (XElement subst in root.Descendants().Where(
            e => e.Annotation<GveChange>()?.Type == GveChangeType.Substitution)
            .ToList())
        {
            string id = subst.Annotation<GveChange>()!.OperationId;
            bool HasChild(GveChangeType type) => subst.Elements()
                .Select(e => e.Annotation<GveChange>())
                .Any(c => c?.Type == type && c.OperationId == id);

            if (HasChild(GveChangeType.Deletion) &&
                HasChild(GveChangeType.Insertion))
            {
                continue;
            }

            // detach nodes before moving them, or they would be copied
            // without their annotations
            List<XNode> nodes = [.. subst.Nodes()];
            subst.RemoveNodes();
            subst.ReplaceWith(nodes);
        }
    }

    /// <summary>
    /// Renders the specified text linear tree.
    /// </summary>
    /// <param name="tree">The root node of the text tree.</param>
    /// <param name="context">The renderer context.</param>
    /// <returns>Rendered output.</returns>
    /// <exception cref="ArgumentNullException">tree or context</exception>
    /// <exception cref="InvalidOperationException">invalid context type
    /// </exception>
    protected override XElement DoRender(TreeNode<ExportedSegment> tree,
        IRendererContext context)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(context);

        if (context is not GveRendererContext gveContext)
        {
            throw new InvalidOperationException(
                $"Context must be of type {nameof(GveRendererContext)}.");
        }

        GveFeatureMapper mapper = new(gveContext);
        XElement content = new(CONTENT_NAME);
        XElement current = content;

        // add line element if requested
        XName? lineName = string.IsNullOrEmpty(_options.LineElement)
            ? null : _options.ResolvePrefixedName(_options.LineElement);
        if (lineName != null)
        {
            XElement line = new(lineName);
            current.Add(line);
            current = line;
        }

        TreeNode<ExportedSegment>? sourceNode = tree.FirstChild;

        // collect segments and find the elements wrapping them
        List<TreeNode<ExportedSegment>> nodes = GetSegments(sourceNode,
            lineName != null);
        IList<GveChange>[] changes = new GveChangeMapper(
            gveContext.Operations ?? []).Map(nodes);
        if (string.IsNullOrEmpty(_options.SubstElement))
        {
            for (int i = 0; i < changes.Length; i++)
            {
                changes[i] = [.. changes[i].Where(
                    c => c.Type != GveChangeType.Substitution)];
            }
        }

        // the changes whose elements are currently open, from the outermost
        List<GveChange> open = [];

        for (int i = 0; i < nodes.Count; i++)
        {
            TreeNode<ExportedSegment> node = nodes[i];
            string? text = node.Data?.Text;

            // each line end in the version's text starts a new line. Lines
            // include all the other elements, so close them: those which are
            // not finished will be opened again in the next line
            if (lineName != null && text == "\n" && !IsDeleted(node))
            {
                for (int n = open.Count; n > 0; n--) current = current.Parent!;
                open.Clear();

                XElement line = new(lineName);
                current.Parent!.Add(line);
                current = line;
                continue;
            }

            // close the elements which do not include this segment. When an
            // outer element ends before an inner one, the latter is split
            int common = 0;
            while (common < open.Count && common < changes[i].Count
                && open[common] == changes[i][common])
            {
                common++;
            }
            for (int n = open.Count; n > common; n--) current = current.Parent!;
            open.RemoveRange(common, open.Count - common);

            // open the elements starting from this segment
            foreach (GveChange change in changes[i].Skip(common))
            {
                XElement element = new(GetElementName(change.Type));
                element.AddAnnotation(change);
                if (!string.IsNullOrEmpty(_options.SourceAttribute))
                {
                    element.SetAttributeValue(_options.SourceAttribute,
                        "#" + GveOperationListRenderer.GetXmlId(
                            change.OperationId, gveContext.OperationIdPrefix));
                }
                current.Add(element);
                current = element;
                open.Add(change);
            }

            // add trace comment if requested
            if (_options.UseTraceComments)
                current.Add(new XComment(BuildComment(node)));

            if (!string.IsNullOrEmpty(text))
            {
                // wrap the text if it has features to be rendered
                string? key = string.IsNullOrWhiteSpace(text)
                    ? null : mapper.GetTextKey(node.Data!.Features);
                AddText(key == null
                    ? current
                    : GetTextElement(current, key, node.Data!.Features!), text);
            }
        }

        UnwrapIncompleteSubst(content);
        foreach (XElement element in content.Descendants().ToList())
        {
            if (element.Annotation<TextFeatures>() is TextFeatures features)
                mapper.ApplyText(element, features.Features);
        }
        mapper.ApplyChanges(content);
        new GveChangeLinker(_options, gveContext).Link(content, nodes,
            tree.Data?.Features?.Find(f =>
                f.Name == CompositeTextTreeFilter.F_SUBTREE_ID)?.Value);

        return content;
    }
}

/// <summary>
/// Options for <see cref="GveTeiTextTreeRenderer"/>. Names of elements can have
/// a namespace prefix; when they have none, they are in the TEI namespace.
/// </summary>
public class GveTeiTextTreeRendererOptions : NamespaceOptions
{
    /// <summary>
    /// Gets or sets the name of the element for added text.
    /// </summary>
    public string AddElement { get; set; } = "tei:add";

    /// <summary>
    /// Gets or sets the name of the element for deleted text.
    /// </summary>
    public string DelElement { get; set; } = "tei:del";

    /// <summary>
    /// Gets or sets the name of the element wrapping a deleted text followed
    /// by the text which replaced it. If null or empty, they are not wrapped.
    /// </summary>
    public string? SubstElement { get; set; } = "tei:subst";

    /// <summary>
    /// Gets or sets the name of the element wrapping the text whose features
    /// are rendered by mappings with target
    /// <see cref="GveFeatureTarget.Text"/>.
    /// </summary>
    public string TextElement { get; set; } = "tei:seg";

    /// <summary>
    /// Gets or sets the name of the attribute pointing to the operation which
    /// made a change. If null or empty, no attribute is added.
    /// </summary>
    public string? SourceAttribute { get; set; } = "source";

    /// <summary>
    /// Gets or sets the name of the element wrapping each line of the text
    /// (e.g. <c>tei:l</c>). If null or empty, there is no such element.
    /// Lines are those of the version: a deleted line end does not start a new
    /// one, and it is rendered with <see cref="LineBreakElement"/>.
    /// </summary>
    public string? LineElement { get; set; }

    /// <summary>
    /// Gets or sets the name of the empty element to replace each newline
    /// character with (e.g. <c>tei:lb</c>). If null or empty, newlines are
    /// kept as they are. When <see cref="LineElement"/> is set, this is used
    /// only for deleted line ends, and it is <c>tei:lb</c> by default.
    /// </summary>
    public string? LineBreakElement { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to add a <c>substJoin</c>
    /// element for each operation whose change is represented by more elements
    /// for deleted or added text, like in moves, swaps, and split changes;
    /// unless they are just the two children of the same
    /// <see cref="SubstElement"/>. These links are at the end of each version,
    /// and the elements they point to get an <c>xml:id</c>.
    /// </summary>
    public bool JoinChanges { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to add a <c>listTranspose</c>
    /// element at the end of each version including swaps. This has a
    /// <c>transpose</c> for each of them, pointing to the swapped segments at
    /// their original places, in the order they have after the swap.
    /// </summary>
    public bool ListTranspositions { get; set; }

    /// <summary>
    /// Gets or sets the prefix of the XML IDs added to the elements pointed to
    /// by <see cref="JoinChanges"/> and <see cref="ListTranspositions"/>. It
    /// is followed by the tag of the version and a number, e.g.
    /// <c>ch-v4-1</c>.
    /// </summary>
    public string ChangeIdPrefix { get; set; } = "ch-";

    /// <summary>
    /// True to add trace comments to the output. This adds a comment
    /// with information about each node processed in the tree during
    /// its rendering.
    /// </summary>
    public bool UseTraceComments { get; set; }

    /// <summary>
    /// Initializes a new instance of the
    /// <see cref="GveTeiTextTreeRendererOptions"/> class.
    /// </summary>
    public GveTeiTextTreeRendererOptions()
    {
        DefaultNsPrefix = "tei";
    }
}

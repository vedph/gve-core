using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Core.Text;
using Proteus.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// The result of <see cref="GveRenderingPipeline"/>.
/// </summary>
public sealed class GveRendition
{
    /// <summary>
    /// Gets the tree of versions after applying all the tree filters.
    /// </summary>
    public required TreeNode<ExportedSegment> Tree { get; init; }

    /// <summary>
    /// Gets the element with all the rendered versions, or null when there
    /// are no versions to render.
    /// </summary>
    public XElement? Versions { get; init; }

    /// <summary>
    /// Gets the element with the list of operations, or null if none.
    /// </summary>
    public XElement? Operations { get; init; }

    /// <summary>
    /// Gets the final text: this is the document, or just the versions when
    /// there is no document template, after applying all the text filters.
    /// It is null when there are no versions to render.
    /// </summary>
    public string? Text { get; init; }
}

/// <summary>
/// Rendering pipeline for snapshots. This builds the tree of each version,
/// applies any number of filters to it, renders it, and optionally puts the
/// result in a document and filters its text. You can get a configured
/// pipeline from <see cref="GveRenderingFactory"/>, or build your own.
/// <para>A pipeline can be used any number of times, but not concurrently.
/// </para>
/// </summary>
public sealed class GveRenderingPipeline
{
    /// <summary>
    /// The name of the processing instruction to be replaced with the versions
    /// in the document template.
    /// </summary>
    public const string PI_VERSIONS = "gve-versions";

    /// <summary>
    /// The name of the processing instruction to be replaced with the list of
    /// operations in the document template.
    /// </summary>
    public const string PI_OPERATIONS = "gve-operations";

    /// <summary>
    /// The name of the feature added to the nodes of trees when they have other
    /// features to be rendered with their text. Its value is the same only for
    /// the nodes whose rendered features are the same. So, a filter merging
    /// nodes must take it into account.
    /// </summary>
    public const string F_TEXT = "$text";

    /// <summary>
    /// Gets the tree builder.
    /// </summary>
    public GveTextTreeBuilder TreeBuilder { get; } = new();

    /// <summary>
    /// Gets the filters to apply to the tree with all the versions.
    /// </summary>
    public IList<ITextTreeFilter> TextTreeFilters { get; } = [];

    /// <summary>
    /// Gets the renderer for the tree with all the versions.
    /// </summary>
    public ITextTreeRenderer<XElement> TextTreeRenderer { get; }

    /// <summary>
    /// Gets or sets the prefix added to the ID of an operation to build its
    /// XML ID.
    /// </summary>
    public string OperationIdPrefix { get; set; } =
        GveOperationListRenderer.DEFAULT_ID_PREFIX;

    /// <summary>
    /// Gets or sets a value indicating whether the list of operations includes
    /// their text.
    /// </summary>
    public bool IncludeOperationCode { get; set; } = true;

    /// <summary>
    /// Gets the rules to select features and render them.
    /// </summary>
    public IList<GveFeatureMapping> FeatureMappings { get; } = [];

    /// <summary>
    /// Gets or sets the optional document template. This is an XML document
    /// where the processing instructions <c>gve-versions</c> and
    /// <c>gve-operations</c> will be replaced by the respective elements.
    /// </summary>
    /// <exception cref="ArgumentException">no versions instruction in
    /// template</exception>
    /// <exception cref="XmlException">template is not valid XML</exception>
    public string? DocumentTemplate
    {
        get;
        set
        {
            if (!string.IsNullOrEmpty(value)) ParseTemplate(value);
            field = value;
        }
    }

    /// <summary>
    /// Gets the filters to apply to the final text.
    /// </summary>
    public IList<ITextFilter> TextFilters { get; } = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GveRenderingPipeline"/>
    /// class.
    /// </summary>
    /// <param name="renderer">The renderer.</param>
    /// <exception cref="ArgumentNullException">renderer</exception>
    public GveRenderingPipeline(ITextTreeRenderer<XElement> renderer)
    {
        TextTreeRenderer = renderer
            ?? throw new ArgumentNullException(nameof(renderer));
    }

    /// <summary>
    /// Serializes the specified node. This does not indent, because it would
    /// add whitespaces to the text, and does not change newlines according to
    /// the operating system.
    /// </summary>
    private static string GetText(XNode node)
    {
        StringBuilder sb = new();
        using (XmlWriter writer = XmlWriter.Create(sb, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.Entitize,
            NamespaceHandling = NamespaceHandling.OmitDuplicates
        }))
        {
            node.WriteTo(writer);
        }
        string? declaration = (node as XDocument)?.Declaration?.ToString();
        return declaration == null
            ? sb.ToString() : declaration + "\n" + sb.ToString();
    }

    private static XDocument ParseTemplate(string template)
    {
        XDocument document = XDocument.Parse(template,
            LoadOptions.PreserveWhitespace);
        return document.Root!.DescendantNodes()
            .OfType<XProcessingInstruction>()
            .Any(pi => pi.Target == PI_VERSIONS)
            ? document
            : throw new ArgumentException("The document template has no " +
                $"{PI_VERSIONS} processing instruction", nameof(template));
    }

    private static XDocument BuildDocument(string template, XElement versions,
        XElement? operations)
    {
        XDocument document = ParseTemplate(template);

        foreach (XProcessingInstruction pi in document.Root!.DescendantNodes()
            .OfType<XProcessingInstruction>().ToList())
        {
            // elements are copied because they might be used more than once
            if (pi.Target == PI_VERSIONS)
            {
                pi.ReplaceWith(new XElement(versions));
            }
            else if (pi.Target == PI_OPERATIONS)
            {
                if (operations == null) pi.Remove();
                else pi.ReplaceWith(new XElement(operations));
            }
        }
        return document;
    }

    private async Task<string?> FilterTextAsync(string text,
        GveRendererContext context)
    {
        object? current = text;
        foreach (ITextFilter filter in TextFilters.Where(f => !f.IsDisabled))
        {
            // adapt the text to the type required by the filter
            if (!filter.TextType.IsInstanceOfType(current))
            {
                string s = current is XElement e
                    ? GetText(e) : current!.ToString()!;
                if (filter.TextType == typeof(string)) current = s;
                else if (filter.TextType == typeof(StringBuilder))
                    current = new StringBuilder(s);
                else if (filter.TextType == typeof(XElement))
                    current = XElement.Parse(s, LoadOptions.PreserveWhitespace);
                else
                {
                    throw new InvalidOperationException("Unsupported text " +
                        $"type {filter.TextType} for filter {filter.GetType()}");
                }
            }
            await filter.ResetAsync(context);
            current = await filter.ApplyAsync(current, context);
            if (current == null) return null;
        }
        return current is XElement element
            ? GetText(element) : current.ToString();
    }

    private static void MarkTextFeatures(TreeNode<ExportedSegment> tree,
        GveFeatureMapper mapper)
    {
        if (!mapper.HasMappings(GveFeatureTarget.Text)) return;

        Dictionary<string, int> numbers = [];
        foreach (TreeNode<ExportedSegment> version in tree.Children)
        {
            for (TreeNode<ExportedSegment>? node = version.FirstChild;
                node != null; node = node.FirstChild)
            {
                string? key = mapper.GetTextKey(node.Data?.Features);
                if (key == null) continue;
                if (!numbers.TryGetValue(key, out int n))
                {
                    n = numbers.Count + 1;
                    numbers[key] = n;
                }
                node.Data!.AddFeature(F_TEXT, $"{n}");
            }
        }
    }

    /// <summary>
    /// Renders the versions got by executing the specified operations.
    /// </summary>
    /// <param name="context">The context after executing the operations.</param>
    /// <param name="operations">The operations.</param>
    /// <returns>The rendition.</returns>
    /// <exception cref="ArgumentNullException">context or operations
    /// </exception>
    public async Task<GveRendition> RenderAsync(
        ChainOperationContext<char> context,
        IList<CharChainOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(operations);

        GveRendererContext rendererContext = new()
        {
            OpContext = context,
            Operations = [.. operations],
            OperationIdPrefix = OperationIdPrefix,
            FeatureMappings = [.. FeatureMappings]
        };

        TreeNode<ExportedSegment> tree = TreeBuilder.Build(context, operations);
        MarkTextFeatures(tree, new GveFeatureMapper(rendererContext));
        foreach (ITextTreeFilter filter in TextTreeFilters)
            tree = filter.Apply(tree, context);

        XElement? list = new GveOperationListRenderer
        {
            OperationIdPrefix = OperationIdPrefix,
            IncludeCode = IncludeOperationCode
        }.Render(operations, rendererContext);

        XElement? versions = tree.HasChildren
            ? TextTreeRenderer.Render(tree, rendererContext) : null;

        return new GveRendition
        {
            Tree = tree,
            Versions = versions,
            Operations = list,
            Text = versions == null ? null : await FilterTextAsync(GetText(
                string.IsNullOrEmpty(DocumentTemplate)
                    ? versions
                    : BuildDocument(DocumentTemplate, versions, list)),
                rendererContext)
        };
    }
}

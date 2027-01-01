using Fusi.Tools.Configuration;
using Fusi.Tools.Data;
using Proteus.Core.Text;
using Proteus.Rendering;
using System;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Composite TEI renderer which represents all the versions as readings of
/// a single apparatus entry: <c>app</c> includes a <c>lem</c> for the preferred
/// version, if any, and <c>rdg</c> for the others; and each of them has a
/// <c>mod</c> element with the version's content.
/// <para>Tag: <c>text-tree-renderer.composite.gve-tei-app</c>.</para>
/// </summary>
/// <seealso cref="GveTeiCompositeTextTreeRenderer" />
[Tag("text-tree-renderer.composite.gve-tei-app")]
public sealed class GveTeiAppTextTreeRenderer :
    GveTeiCompositeTextTreeRenderer,
    IConfigurable<GveTeiAppTextTreeRendererOptions>
{
    private GveTeiAppTextTreeRendererOptions _options = new();

    /// <summary>
    /// Configures this renderer with the specified options.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">options</exception>
    /// <exception cref="ArgumentException">invalid options</exception>
    public void Configure(GveTeiAppTextTreeRendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        GveNamespaceHelper.CheckNames(options, options.WrapperElement,
            options.VersionElement);
        _options = options;
    }

    /// <summary>
    /// Creates the element including all the versions.
    /// </summary>
    /// <returns>The element.</returns>
    protected override XElement CreateRoot() => new(NamespaceOptions.TEI + "app");

    private bool IsPreferred(string? tag) => _options.PreferredTag switch
    {
        null or "" => false,
        "$first" => VersionIndex == 0,
        "$last" => VersionIndex + 1 == VersionCount,
        _ => tag == _options.PreferredTag
    };

    /// <summary>
    /// Adds a version to the root element.
    /// </summary>
    /// <param name="root">The root element.</param>
    /// <param name="tag">The version tag.</param>
    /// <param name="content">The element containing the content of the version.
    /// </param>
    protected override void AddVersion(XElement root, string? tag,
        XElement content)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(content);

        bool preferred = IsPreferred(tag);
        XElement reading = new(
            NamespaceOptions.TEI + (preferred ? "lem" : "rdg"));
        XElement target = reading;

        if (!string.IsNullOrEmpty(_options.VersionElement))
        {
            target = new XElement(
                _options.ResolvePrefixedName(_options.VersionElement));
            reading.Add(target);
        }
        if (tag != null && !string.IsNullOrEmpty(_options.VersionAttribute))
            target.SetAttributeValue(_options.VersionAttribute, tag);
        target.Add(content.Nodes());
        AddVersionFeatures(target, tag);

        // in TEI the lemma, if any, must come before all the readings
        if (preferred) root.AddFirst(reading);
        else root.Add(reading);
    }

    /// <summary>
    /// Renders the specified tree.
    /// </summary>
    /// <param name="tree">The tree with all the versions.</param>
    /// <param name="context">The context.</param>
    /// <returns>Rendered output, or null if there are no versions.</returns>
    protected override XElement? DoRender(TreeNode<ExportedSegment> tree,
        IRendererContext context)
    {
        XElement? app = base.DoRender(tree, context);

        return app == null || string.IsNullOrEmpty(_options.WrapperElement)
            ? app
            : new XElement(
                _options.ResolvePrefixedName(_options.WrapperElement), app);
    }
}

/// <summary>
/// Options for <see cref="GveTeiAppTextTreeRenderer"/>.
/// </summary>
public class GveTeiAppTextTreeRendererOptions : NamespaceOptions
{
    /// <summary>
    /// Gets or sets the tag of the version to be rendered as the preferred
    /// one (<c>lem</c>), e.g. <c>v4</c>. All the others are rendered as
    /// readings (<c>rdg</c>). You can also use <c>$last</c> or <c>$first</c>
    /// for the last or first rendered version. When not set, there is no
    /// preferred version.
    /// </summary>
    public string? PreferredTag { get; set; }

    /// <summary>
    /// Gets or sets the name of the element wrapping <c>app</c>, e.g.
    /// <c>tei:p</c>. In TEI, <c>app</c> cannot be a direct child of
    /// <c>body</c> or <c>div</c>. If null or empty, there is no wrapper.
    /// </summary>
    public string? WrapperElement { get; set; }

    /// <summary>
    /// Gets or sets the name of the element with the version's content, inside
    /// <c>lem</c> or <c>rdg</c>. If null or empty, the content is directly
    /// inside them.
    /// </summary>
    public string? VersionElement { get; set; } = "tei:mod";

    /// <summary>
    /// Gets or sets the name of the attribute with the version's tag. This is
    /// added to the version's element, or to <c>lem</c>/<c>rdg</c> when there
    /// is no such element. If null or empty, there is no attribute.
    /// </summary>
    public string? VersionAttribute { get; set; } = "n";

    /// <summary>
    /// Initializes a new instance of the
    /// <see cref="GveTeiAppTextTreeRendererOptions"/> class.
    /// </summary>
    public GveTeiAppTextTreeRendererOptions()
    {
        DefaultNsPrefix = "tei";
    }
}

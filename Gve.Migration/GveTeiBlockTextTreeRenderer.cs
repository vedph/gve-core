using Fusi.Tools.Configuration;
using Proteus.Core.Text;
using System;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Composite TEI renderer which represents each version as an independent
/// block of text, one after another: by default, <c>div</c> includes an
/// <c>ab</c> for each version.
/// <para>Tag: <c>text-tree-renderer.composite.gve-tei-block</c>.</para>
/// </summary>
/// <seealso cref="GveTeiCompositeTextTreeRenderer" />
[Tag("text-tree-renderer.composite.gve-tei-block")]
public sealed class GveTeiBlockTextTreeRenderer :
    GveTeiCompositeTextTreeRenderer,
    IConfigurable<GveTeiBlockTextTreeRendererOptions>
{
    private GveTeiBlockTextTreeRendererOptions _options = new();

    /// <summary>
    /// Configures this renderer with the specified options.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">options</exception>
    /// <exception cref="ArgumentException">invalid options</exception>
    public void Configure(GveTeiBlockTextTreeRendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrEmpty(options.RootElement) ||
            string.IsNullOrEmpty(options.BlockElement))
        {
            throw new ArgumentException("The names of the root and block " +
                "elements are required", nameof(options));
        }
        GveNamespaceHelper.CheckNames(options, options.RootElement,
            options.BlockElement);
        _options = options;
    }

    /// <summary>
    /// Creates the element including all the versions.
    /// </summary>
    /// <returns>The element.</returns>
    protected override XElement CreateRoot() =>
        new(_options.ResolvePrefixedName(_options.RootElement));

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

        XElement block = new(
            _options.ResolvePrefixedName(_options.BlockElement));
        if (!string.IsNullOrEmpty(_options.BlockType))
            block.SetAttributeValue("type", _options.BlockType);
        if (tag != null && !string.IsNullOrEmpty(_options.VersionAttribute))
            block.SetAttributeValue(_options.VersionAttribute, tag);
        block.Add(content.Nodes());
        AddVersionFeatures(block, tag);
        root.Add(block);
    }
}

/// <summary>
/// Options for <see cref="GveTeiBlockTextTreeRenderer"/>.
/// </summary>
public class GveTeiBlockTextTreeRendererOptions : NamespaceOptions
{
    /// <summary>
    /// Gets or sets the name of the element including all the versions.
    /// </summary>
    public string RootElement { get; set; } = "tei:div";

    /// <summary>
    /// Gets or sets the name of the element including a version.
    /// </summary>
    public string BlockElement { get; set; } = "tei:ab";

    /// <summary>
    /// Gets or sets the value of the <c>type</c> attribute of each version.
    /// If null or empty, there is no attribute.
    /// </summary>
    public string? BlockType { get; set; } = "version";

    /// <summary>
    /// Gets or sets the name of the attribute with the version's tag. If null
    /// or empty, there is no attribute.
    /// </summary>
    public string? VersionAttribute { get; set; } = "n";

    /// <summary>
    /// Initializes a new instance of the
    /// <see cref="GveTeiBlockTextTreeRendererOptions"/> class.
    /// </summary>
    public GveTeiBlockTextTreeRendererOptions()
    {
        DefaultNsPrefix = "tei";
    }
}

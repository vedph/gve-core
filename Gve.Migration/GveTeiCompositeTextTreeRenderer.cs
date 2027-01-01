using Fusi.Tools.Data;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using Proteus.Rendering.Renderers;
using System;
using System.Linq;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Base class for the renderers which arrange the contents of versions,
/// each rendered by the inner component, into a structure. Derive from this
/// class to define your own structure.
/// </summary>
/// <seealso cref="CompositeTextTreeRenderer{THandledType}" />
public abstract class GveTeiCompositeTextTreeRenderer :
    CompositeTextTreeRenderer<XElement>
{
    private GveFeatureMapper? _mapper;

    /// <summary>
    /// Gets the index of the version being rendered.
    /// </summary>
    protected int VersionIndex { get; private set; }

    /// <summary>
    /// Gets the count of the versions to be rendered.
    /// </summary>
    protected int VersionCount { get; private set; }

    /// <summary>
    /// Gets the tag of the version represented by the specified tree.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <returns>Tag or null.</returns>
    /// <exception cref="ArgumentNullException">tree</exception>
    protected static string? GetVersionTag(TreeNode<ExportedSegment> tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return tree.Data?.Features?.Find(
            f => f.Name == CompositeTextTreeFilter.F_SUBTREE_ID)?.Value;
    }

    /// <summary>
    /// Called before rendering each version.
    /// </summary>
    /// <param name="tree">The tree with all the versions.</param>
    /// <param name="context">The context.</param>
    /// <param name="index">The index of the version.</param>
    protected override void OnBeforeRendering(TreeNode<ExportedSegment> tree,
        IRendererContext context, int index)
    {
        ArgumentNullException.ThrowIfNull(tree);
        VersionIndex = index;
        VersionCount = tree.Children.Count;
    }

    /// <summary>
    /// Creates the element including all the versions.
    /// </summary>
    /// <returns>The element.</returns>
    protected abstract XElement CreateRoot();

    /// <summary>
    /// Adds a version to the root element.
    /// </summary>
    /// <param name="root">The root element.</param>
    /// <param name="tag">The version tag.</param>
    /// <param name="content">The element containing the content of the version.
    /// Only its children must be added to the root.</param>
    protected abstract void AddVersion(XElement root, string? tag,
        XElement content);

    /// <summary>
    /// Adds the features of the version to the specified element, according
    /// to the mappings with target <see cref="GveFeatureTarget.Version"/>.
    /// Call this after adding the content and attributes of the version.
    /// </summary>
    /// <param name="element">The element representing the version.</param>
    /// <param name="tag">The version tag.</param>
    /// <exception cref="ArgumentNullException">element</exception>
    protected void AddVersionFeatures(XElement element, string? tag)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (tag != null) _mapper?.ApplyVersion(element, tag);
    }

    /// <summary>
    /// Composes the result for the specified version into
    /// <paramref name="target" />.
    /// </summary>
    /// <param name="tree">The tree of the version.</param>
    /// <param name="context">The rendering context.</param>
    /// <param name="result">The rendered version.</param>
    /// <param name="target">The compose target.</param>
    /// <returns>The composed target.</returns>
    protected override XElement ComposeResult(TreeNode<ExportedSegment> tree,
        IRendererContext context, XElement? result, XElement? target)
    {
        target ??= CreateRoot();
        if (result != null) AddVersion(target, GetVersionTag(tree), result);
        return target;
    }

    /// <summary>
    /// Renders the specified tree.
    /// </summary>
    /// <param name="tree">The tree with all the versions.</param>
    /// <param name="context">The context.</param>
    /// <returns>Rendered output, or null if there are no versions.</returns>
    /// <exception cref="InvalidOperationException">no inner component
    /// </exception>
    protected override XElement? DoRender(TreeNode<ExportedSegment> tree,
        IRendererContext context)
    {
        if (Component == null)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} requires a renderer for each version");
        }

        _mapper = context is GveRendererContext gveContext
            ? new GveFeatureMapper(gveContext) : null;
        XElement? root = base.DoRender(tree, context);

        // put each version in its own line: this is safe because the root
        // element only includes other elements
        foreach (XElement child in root?.Elements().ToList() ?? [])
            child.AddBeforeSelf("\n");
        root?.Add("\n");

        return root;
    }
}

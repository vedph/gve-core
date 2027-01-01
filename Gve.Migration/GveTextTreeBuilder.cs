using Fusi.Tools;
using Fusi.Tools.Configuration;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;

namespace Gve.Migration;

/// <summary>
/// A class that builds a linear tree representing a text version derived from
/// a GVE chain. The built tree has a blank root node, and a single branch
/// stemming from it, where each node represents one character and is parent of
/// the next character node.
/// </summary>
public sealed class GveTextTreeBuilder :
    IConfigurable<GveTextTreeBuilderOptions>
{
    /// <summary>
    /// Gets or sets the filter features names. When set, only features with
    /// names equal to any of the names in this list are included in the tree.
    /// This does not affect the marks of added and deleted text, which are
    /// always included; nor the trace features in the chain, which never are.
    /// </summary>
    public HashSet<string>? FeatureNames { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="FeatureNames"/> is
    /// inverted, i.e. it represents features to exclude from the tree.
    /// </summary>
    public bool IsFilterInverted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to include deleted nodes
    /// in the tree. When this is true, nodes deleted by delete, replace, move,
    /// or swap operations are included at the place they were deleted from,
    /// with a <see cref="OperationFeature.F_TRACE_DELETED"/> feature. To this
    /// end, each version is built by replaying the operations which led to it
    /// from the base text, so that only the changes made in its ancestors are
    /// taken into account. The changes undergone by a text before being moved
    /// or swapped stay at its original place.
    /// </summary>
    public bool IncludeDeleted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to build version trees only
    /// for those versions which are staged, i.e. marked by a global
    /// <see cref="OperationFeature.F_VERSION"/> feature.
    /// </summary>
    public bool StagedOnly { get; set; }

    /// <summary>
    /// Gets or sets the list of the text version tags to build trees for.
    /// If null or empty, all the versions will be built. Note that this filter
    /// might still be modified by <see cref="StagedOnly"/> when true.
    /// </summary>
    public HashSet<string>? VersionTags { get; set; }

    /// <summary>
    /// Gets or sets the version from which the history of each version starts.
    /// The changes made before it are not included.
    /// </summary>
    public GveHistoryStart HistoryStart { get; set; }

    /// <summary>
    /// Configures this builder with the specified options.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">options</exception>
    public void Configure(GveTextTreeBuilderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        FeatureNames = options.FeatureNames;
        IsFilterInverted = options.IsFilterInverted;
        IncludeDeleted = options.IncludeDeleted;
        StagedOnly = options.StagedOnly;
        VersionTags = options.VersionTags;
        HistoryStart = options.HistoryStart;
    }

    /// <summary>
    /// Get the operation ID from the specified trace feature value.
    /// The operation ID starts at the beginning of the value and ends at the
    /// first space character.
    /// </summary>
    /// <param name="value">Value or null.</param>
    /// <returns>Operation ID or null.</returns>
    private static string? GetOpid(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        int i = value.IndexOf(' ');
        return i < 0 ? value : value[..i];
    }

    /// <summary>
    /// Gets the text corresponding to the specified version tree.
    /// </summary>
    /// <param name="tree">The root node of the tree to get text from.</param>
    /// <param name="wrapDeleted">if set to <c>true</c>, wrap deleted text
    /// in braces.</param>
    /// <returns>Text.</returns>
    /// <exception cref="ArgumentNullException">tree</exception>
    public static string GetTreeText(TreeNode<ExportedSegment> tree,
        bool wrapDeleted = false)
    {
        ArgumentNullException.ThrowIfNull(tree);

        StringBuilder sb = new();

        if (!wrapDeleted)
        {
            tree.Traverse(node =>
            {
                if (node.Data != null) sb.Append(node.Data.Text);
                return true;
            });
            return sb.ToString();
        }

        // traverse all nodes wrapping deleted text in braces
        string? currentOpid = null;
        tree.Traverse(node =>
        {
            if (node.Data == null) return true;

            // get $del feature and its operation ID from it if any
            StringPair? deletedFeature = node.Data.Features?.FirstOrDefault(f =>
                f.Name == OperationFeature.F_TRACE_DELETED);
            string? opid = GetOpid(deletedFeature?.Value);

            // if there is a $del feature:
            if (opid != null)
            {
                // if not inside a deleted segment, we need to start one
                if (currentOpid == null)
                {
                    currentOpid = opid;
                    sb.Append('{');
                }
                // else if we are inside a deleted segment and the ID is the same,
                // we end it and start a new one
                else if (currentOpid != opid)
                {
                    // end of deleted segment
                    sb.Append('}');
                    // start of new deleted segment
                    currentOpid = opid;
                    sb.Append('{');
                }
            }
            // else if we were inside a deleted segment but this node has no
            // $del, end the segment
            else if (currentOpid != null)
            {
                // end of deleted segment
                currentOpid = null;
                sb.Append('}');
            }

            // always append the text
            sb.Append(node.Data.Text);

            // append newline if this is the end of a line
            if (node.Data?.Features?.Any(
                f => f.Name == ExportedSegment.F_EOL_TAIL) == true)
            {
                sb.AppendLine();
            }

            return true;
        });

        // close any open deletion segment at the end
        if (currentOpid != null) sb.Append('}');

        return sb.ToString();
    }

    /// <summary>
    /// Get one node from each character in the specified text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>A list of nodes.</returns>
    private static List<ChainNode<char>> GetNodesFrom(string text)
    {
        List<ChainNode<char>> nodes = new(text.Length);
        foreach (char c in text)
            nodes.Add(new ChainNode<char>(c, c.ToString()));
        return nodes;
    }

    /// <summary>
    /// Test whether the specified feature name is included by the filter set.
    /// Trace features are never included, because this builder adds its own
    /// marks.
    /// </summary>
    /// <param name="name">Feature name.</param>
    /// <returns>True if included.</returns>
    private bool IsFeatureIncluded(string name)
    {
        if (name.StartsWith(OperationFeature.F_TRACE_PREFIX,
            StringComparison.Ordinal))
        {
            return false;
        }
        if (FeatureNames == null) return true;
        return IsFilterInverted ^ FeatureNames.Contains(name);
    }

    /// <summary>
    /// Gets the name of the alteration stage represented by the version with
    /// the specified tag. Each operation generates an alteration, but only
    /// those marked by their own <see cref="OperationFeature.F_VERSION"/>
    /// feature are alteration stages.
    /// </summary>
    /// <param name="context">The context after executing the operations.</param>
    /// <param name="tag">The version tag.</param>
    /// <returns>The stage name, which is empty if the feature has no value;
    /// or null if the version is not an alteration stage.</returns>
    /// <exception cref="ArgumentNullException">context or tag</exception>
    public static string? GetStageName(ChainOperationContext<char> context,
        string tag)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tag);

        // this looks at the operation rather than at the features of the
        // version, because they might come from its ancestors
        OperationFeature? feature = context.Steps
            .FindLast(s => s.OutputTag == tag)?.Operation.Features
            .LastOrDefault(f => f.Name == OperationFeature.F_VERSION
                && !f.IsNegated);
        return feature == null ? null : feature.Value ?? "";
    }

    /// <summary>
    /// Gets the steps leading to the version with the specified tag from the
    /// nearest alteration stage it derives from, or from the base text when
    /// there is no such stage.
    /// </summary>
    /// <param name="context">The context after executing the operations.</param>
    /// <param name="tag">The version tag.</param>
    /// <returns>Steps in their order; the input tag of the first one is the
    /// version they start from. This is empty for a base text.</returns>
    /// <exception cref="ArgumentNullException">context or tag</exception>
    public static IList<ChainOperationContextStep> GetStageSteps(
        ChainOperationContext<char> context, string tag)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tag);

        List<ChainOperationContextStep> steps = [];
        int i = context.Steps.Count;
        string current = tag;
        do
        {
            // always go back, so that this ends whatever the tags
            i = i == 0 ? -1 : context.Steps.FindLastIndex(i - 1,
                s => s.OutputTag == current);
            if (i == -1) break;
            steps.Add(context.Steps[i]);
            current = context.Steps[i].InputTag;
        } while (GetStageName(context, current) == null);

        steps.Reverse();
        return steps;
    }

    /// <summary>
    /// Gets the tags of all the versions: first the base text, and then the
    /// outputs of operations in their order, including those without text.
    /// </summary>
    private static List<string> GetVersionTags(
        ChainOperationContext<char> context)
    {
        List<string> outputs = [.. context.Steps.Select(s => s.OutputTag)
            .Distinct()];
        return [.. context.Chain.GetDistinctTags().Except(outputs), .. outputs];
    }

    /// <summary>
    /// Gets the features of the specified node to be exported.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="tagFeats">The features of the nodes in the version being
    /// exported, keyed by node ID.</param>
    /// <returns>Unique features.</returns>
    private List<StringPair> GetFeatures(GveReplayedNode node,
        IDictionary<int, IList<Feature>> tagFeats)
    {
        // the marks of the operations which deleted and placed this node
        HashSet<StringPair> set = [];
        if (node.Deletion != null) set.Add(node.Deletion);
        if (node.Insertion != null) set.Add(node.Insertion);

        // a deleted node has no other feature
        if (node.Deletion != null) return [.. set];

        if (tagFeats.TryGetValue(node.Source.Id, out IList<Feature>? feats))
        {
            // segments cannot be merged when a feature has a null value
            foreach (Feature f in feats.Where(f => IsFeatureIncluded(f.Name)))
                set.Add(new StringPair(f.Name, f.Value ?? ""));
        }

        return [.. set];
    }

    private static TreeNode<ExportedSegment> CreateSubTree(
        string tag, string? version)
    {
        TreeNode<ExportedSegment> root = new()
        {
            Data = new()
        };

        // add sub-id
        root.Data.AddFeature(CompositeTextTreeFilter.F_SUBTREE_ID, tag);

        // add version if any
        if (version != null)
            root.Data.AddFeature(OperationFeature.F_VERSION, version);

        return root;
    }

    /// <summary>
    /// Builds a "multi"-trees wrapper tree consisting of a blank root node
    /// having one child linear tree per version.
    /// This method builds the tree for each version tag with the features
    /// selected in <see cref="FeatureNames"/>. If this is not set, all features
    /// will be included.
    /// </summary>
    /// <param name="context">The execution context.</param>
    /// <param name="operations">The operations executed on the context.</param>
    /// <returns>The blank root of a tree having one child blank node per version,
    /// representing the root of a linear tree for that version.</returns>
    /// <exception cref="ArgumentNullException">chain or operations</exception>
    /// <exception cref="InvalidOperationException">a version was changed in
    /// place</exception>
    public TreeNode<ExportedSegment> Build(
        ChainOperationContext<char> context, IList<CharChainOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(operations);

        // the history of a version changed in place is lost
        ChainOperationContextStep? inPlace = context.Steps.Find(
            s => s.InputTag == s.OutputTag);
        if (inPlace != null)
        {
            throw new InvalidOperationException("Cannot export a snapshot " +
                $"where version {inPlace.InputTag} is changed in place: each " +
                $"operation must generate a new version ({inPlace.Operation})");
        }

        TreeNode<ExportedSegment> multi = new();

        // replay the operations to get the history of each version
        GveVersionReplayer? fullReplayer =
            HistoryStart == GveHistoryStart.BaseText ? new(context) : null;

        // for each version tag
        foreach (string tag in GetVersionTags(context))
        {
            // if staged-only version, skip if this is not staged
            string? version = GetStageName(context, tag);
            if (StagedOnly && version == null) continue;

            // if version tags are set, skip if this is not in the list
            if (VersionTags?.Count > 0 && !VersionTags.Contains(tag)) continue;

            // create blank root and add it to the multi-tree as a child
            // with version tag as its subtree ID
            TreeNode<ExportedSegment> current =
                multi.AddChild(CreateSubTree(tag, version));

            // add a node for each character in the version's history
            GveVersionReplayer replayer = fullReplayer
                ?? new(context, GetStageSteps(context, tag));
            IDictionary<int, IList<Feature>> tagFeats =
                replayer.GetTagFeatures(tag);
            foreach (GveReplayedNode node in replayer.GetNodes(tag))
            {
                if (node.Deletion != null && !IncludeDeleted) continue;

                List<StringPair> features = GetFeatures(node, tagFeats);
                string text = node.Source.Data.ToString();
                current = current.AddChild(new TreeNode<ExportedSegment>
                {
                    Label = text,
                    Data = new ExportedSegment
                    {
                        SourceId = node.Source.Id,
                        Text = text,
                        Features = features.Count == 0 ? null : features
                    }
                });
            }
        }

        return multi;
    }

    /// <summary>
    /// Builds versions linear trees from the specified base text and operations
    /// on it. This method builds the tree for each version tag with the features
    /// selected in <see cref="FeatureNames"/>. If this is not set, all features
    /// will be included.
    /// </summary>
    /// <returns>A dictionary where each version tag is the key and its value
    /// is the root blank node of the corresponding linear text tree.</returns>
    /// <exception cref="ArgumentNullException">text or operations</exception>
    public TreeNode<ExportedSegment> Build(string text,
        IList<CharChainOperation> operations)
    {
        ArgumentNullException.ThrowIfNullOrEmpty(nameof(text));
        ArgumentNullException.ThrowIfNullOrEmpty(nameof(operations));

        // init chain with base text (v0)
        ChainOperationContext<char> context = new();
        context.Chain.Reset(GetNodesFrom(text));
        context.LastTag = "v0";

        // execute all the operations in their order
        List<string> tags = [];
        foreach (CharChainOperation op in operations)
        {
            op.Execute(context);
            tags.Add(context.LastTag);
        }

        return Build(context, operations);
    }
}

/// <summary>
/// Options for <see cref="GveTextTreeBuilder"/>. See its properties for
/// details. Here the defaults are those required by most renditions.
/// </summary>
public class GveTextTreeBuilderOptions
{
    /// <summary>
    /// Gets or sets the names of the features to include, or null to include
    /// all of them.
    /// </summary>
    public HashSet<string>? FeatureNames { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="FeatureNames"/>
    /// are the features to exclude.
    /// </summary>
    public bool IsFilterInverted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to include deleted nodes.
    /// </summary>
    public bool IncludeDeleted { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether to include only staged versions.
    /// </summary>
    public bool StagedOnly { get; set; } = true;

    /// <summary>
    /// Gets or sets the tags of the versions to include, or null to include
    /// all of them.
    /// </summary>
    public HashSet<string>? VersionTags { get; set; }

    /// <summary>
    /// Gets or sets the version from which the history of each version starts.
    /// The changes made before it are not included.
    /// </summary>
    public GveHistoryStart HistoryStart { get; set; }
}

/// <summary>
/// The version from which the history of a version starts.
/// </summary>
public enum GveHistoryStart
{
    /// <summary>The base text: a version has all the changes which led to it.
    /// </summary>
    BaseText = 0,

    /// <summary>
    /// The nearest alteration stage the version derives from, whether it is
    /// exported or not; or the base text when there is no such stage.</summary>
    PreviousStage
}

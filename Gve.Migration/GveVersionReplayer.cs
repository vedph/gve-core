using Fusi.Tools;
using Gve.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Gve.Migration;

/// <summary>
/// A node in the history of a version, as rebuilt by
/// <see cref="GveVersionReplayer"/>: either a node of the version's text, or
/// a node which was deleted from it.
/// </summary>
internal sealed class GveReplayedNode(ChainNode<char> source)
{
    /// <summary>
    /// Gets the chain node.
    /// </summary>
    public ChainNode<char> Source { get; } = source;

    /// <summary>
    /// Gets or sets the mark of the operation which placed this node here, or
    /// null when it belongs to the base text. Its name is
    /// <see cref="OperationFeature.F_TRACE_SEG_OUT"/>, or
    /// <see cref="OperationFeature.F_TRACE_SEG2_OUT"/> for the text which took
    /// the place of the second segment of a swap.
    /// </summary>
    public StringPair? Insertion { get; set; }

    /// <summary>
    /// Gets or sets the mark of the operation which removed this node from
    /// here, or null when it was not removed. Its name is
    /// <see cref="OperationFeature.F_TRACE_DELETED"/>.
    /// </summary>
    public StringPair? Deletion { get; set; }

    /// <summary>
    /// Clones this node.
    /// </summary>
    /// <returns>New node.</returns>
    public GveReplayedNode Clone() => new(Source)
    {
        Insertion = Insertion,
        Deletion = Deletion
    };
}

/// <summary>
/// Rebuilds the history of each version in a chain, by replaying the
/// operations which led to it. Starting from the base text, deleted nodes stay
/// where they are, marked with the operation which deleted them; and new nodes
/// get inserted at their place, marked with the operation which added them.
/// So, each version only depends on its ancestors.
/// <para>Moving or swapping text is equal to deleting it from its place, and
/// inserting it in another one. The changes undergone by that text before this
/// operation stay at its original place.</para>
/// <para>What an operation changed is got from its step, and from the texts of
/// its input and output versions. Trace features are not required, so this
/// also works for operations executed without them. The marks added here have
/// the same names and values as trace features.</para>
/// </summary>
internal sealed class GveVersionReplayer
{
    private readonly ChainOperationContext<char> _context;
    private readonly Dictionary<string, List<GveReplayedNode>> _versions = [];
    private readonly Dictionary<string, IList<ChainNode<char>>> _tagNodes = [];
    private readonly Dictionary<string, Dictionary<int, IList<Feature>>>
        _tagFeatures = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GveVersionReplayer"/>
    /// class, replaying all the operations in the specified context.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <exception cref="ArgumentNullException">context</exception>
    public GveVersionReplayer(ChainOperationContext<char> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        foreach (ChainOperationContextStep step in context.Steps) Replay(step);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GveVersionReplayer"/>
    /// class, replaying only the specified operations. The input version of
    /// the first one is treated as if it were the base text, so that it has no
    /// trace of the previous changes.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="steps">The steps, each having as its input version the
    /// output of the previous one.</param>
    /// <exception cref="ArgumentNullException">context or steps</exception>
    public GveVersionReplayer(ChainOperationContext<char> context,
        IEnumerable<ChainOperationContextStep> steps)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(steps);

        _context = context;
        foreach (ChainOperationContextStep step in steps) Replay(step);
    }

    /// <summary>
    /// Gets the nodes in the history of the version with the specified tag.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <returns>Nodes, including the deleted ones.</returns>
    public IReadOnlyList<GveReplayedNode> GetNodes(string tag)
    {
        // a version which is not the output of any operation is a base text
        if (!_versions.TryGetValue(tag, out List<GveReplayedNode>? nodes))
        {
            nodes = [.. GetTagNodes(tag).Select(n => new GveReplayedNode(n))];
            _versions[tag] = nodes;
        }
        return nodes;
    }

    /// <summary>
    /// Gets the features of the nodes in the version with the specified tag.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <returns>Features keyed by node ID.</returns>
    public IDictionary<int, IList<Feature>> GetTagFeatures(string tag)
    {
        if (!_tagFeatures.TryGetValue(tag,
            out Dictionary<int, IList<Feature>>? features))
        {
            features = _context.GetTagNodeFeatures(tag);
            _tagFeatures[tag] = features;
        }
        return features;
    }

    private IList<ChainNode<char>> GetTagNodes(string tag)
    {
        if (!_tagNodes.TryGetValue(tag, out IList<ChainNode<char>>? nodes))
        {
            nodes = _context.Chain.GetTagNodes(tag);
            _tagNodes[tag] = nodes;
        }
        return nodes;
    }

    /// <summary>
    /// Gets the mark for a node changed by the specified step.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="name">The mark's name.</param>
    /// <param name="n">The ordinal number of the node in its segment.</param>
    /// <returns>Mark, with the format used by trace features.</returns>
    private static StringPair GetMark(ChainOperationContextStep step,
        string name, int n) => new(name,
            $"{step.Operation.Id} {step.InputTag}:{step.OutputTag} {n}");

    /// <summary>
    /// Marks as deleted the nodes with the specified IDs.
    /// </summary>
    /// <returns>The index past the last deleted node.</returns>
    private static int Delete(List<GveReplayedNode> nodes,
        HashSet<int> ids, ChainOperationContextStep step)
    {
        int end = -1, n = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Deletion != null || !ids.Contains(nodes[i].Source.Id))
                continue;
            nodes[i].Deletion = GetMark(step,
                OperationFeature.F_TRACE_DELETED, ++n);
            end = i + 1;
        }
        return end == -1 ? throw GetReplayError(step) : end;
    }

    private static InvalidOperationException GetReplayError(
        ChainOperationContextStep step) =>
        new($"Cannot find what was changed by operation {step}");

    private static string? GetOperationId(string? value) =>
        value?[..value.IndexOf(' ')];

    /// <summary>
    /// Gets the index where text added before the node at the specified index
    /// must be inserted. When that node starts the replacement of a deleted
    /// text, this is before the latter, so that the added text does not get
    /// between them.
    /// </summary>
    private static int GetIndexBefore(List<GveReplayedNode> nodes, int index)
    {
        string? id = GetOperationId(nodes[index].Insertion?.Value);
        while (id != null && index > 0
            && GetOperationId(nodes[index - 1].Deletion?.Value) == id)
        {
            do index--;
            while (index > 0
                && GetOperationId(nodes[index - 1].Deletion?.Value) == id);
            id = GetOperationId(nodes[index].Insertion?.Value);
        }
        return index;
    }

    /// <summary>
    /// Gets the IDs of the nodes in the second segment of a swap.
    /// </summary>
    private static HashSet<int> GetSecondSegmentIds(
        ChainOperationContextStep step, IList<ChainNode<char>> input)
    {
        if (step.Operation is not CharChainSwapOperation swap)
            throw GetReplayError(step);

        int start = swap.To;
        if (!swap.ToAsIndex)
        {
            start = 0;
            while (start < input.Count && input[start].Id != swap.To) start++;
        }
        return [.. input.Skip(start).Take(swap.ToRun).Select(n => n.Id)];
    }

    private void Replay(ChainOperationContextStep step)
    {
        List<GveReplayedNode> nodes =
            [.. GetNodes(step.InputTag).Select(n => n.Clone())];
        IList<ChainNode<char>> input = GetTagNodes(step.InputTag);
        IList<ChainNode<char>> output = GetTagNodes(step.OutputTag);
        HashSet<int> refIds = [.. step.RefNodeIds];

        // the nodes placed by this operation, i.e. those matching the filter
        List<GveReplayedNode> GetNewNodes(Func<int, bool> filter,
            string name = OperationFeature.F_TRACE_SEG_OUT) =>
            [.. output.Where(n => filter(n.Id)).Select((n, i) =>
                new GveReplayedNode(n)
                {
                    Insertion = GetMark(step, name, i + 1)
                })];

        List<GveReplayedNode> GetAddedNodes()
        {
            HashSet<int> inputIds = [.. input.Select(n => n.Id)];
            return GetNewNodes(id => !inputIds.Contains(id));
        }

        OperationType type = step.Operation.Type;
        switch (type)
        {
            case OperationType.Delete:
                Delete(nodes, refIds, step);
                break;

            case OperationType.Replace:
                nodes.InsertRange(Delete(nodes, refIds, step),
                    GetAddedNodes());
                break;

            case OperationType.Swap:
                HashSet<int> refIds2 = GetSecondSegmentIds(step, input);
                int end1 = Delete(nodes, refIds, step);
                int end2 = Delete(nodes, refIds2, step);

                // each segment goes after the one it replaces, and is named
                // after its place
                List<GveReplayedNode> new1 = GetNewNodes(refIds2.Contains);
                List<GveReplayedNode> new2 = GetNewNodes(refIds.Contains,
                    OperationFeature.F_TRACE_SEG2_OUT);

                // start from the rightmost place so that the other index
                // stays valid
                if (end1 > end2)
                {
                    (end1, end2) = (end2, end1);
                    (new1, new2) = (new2, new1);
                }
                nodes.InsertRange(end2, new2);
                nodes.InsertRange(end1, new1);
                break;

            case OperationType.MoveBefore:
            case OperationType.MoveAfter:
                Delete(nodes, refIds, step);
                InsertNextToReference(nodes, output,
                    GetNewNodes(refIds.Contains),
                    type == OperationType.MoveAfter);
                break;

            case OperationType.AddBefore:
            case OperationType.AddAfter:
                InsertNextToReference(nodes, output, GetAddedNodes(),
                    type == OperationType.AddAfter);
                break;
        }

        // the nodes which were not deleted must be those of the version
        if (!nodes.Where(n => n.Deletion == null).Select(n => n.Source.Id)
            .SequenceEqual(output.Select(n => n.Id)))
        {
            throw GetReplayError(step);
        }
        _versions[step.OutputTag] = nodes;
    }

    private static void InsertNextToReference(List<GveReplayedNode> nodes,
        IList<ChainNode<char>> target, List<GveReplayedNode> newNodes,
        bool after)
    {
        if (newNodes.Count == 0) return;

        // the reference node is next to the new ones in the output version
        int first = 0;
        while (target[first].Id != newNodes[0].Source.Id) first++;
        int refIndex = after ? first - 1 : first + newNodes.Count;
        if (refIndex < 0 || refIndex >= target.Count) return;

        int i = nodes.FindIndex(n => n.Deletion == null
            && n.Source.Id == target[refIndex].Id);
        if (i == -1) return;
        nodes.InsertRange(after ? i + 1 : GetIndexBefore(nodes, i), newNodes);
    }
}

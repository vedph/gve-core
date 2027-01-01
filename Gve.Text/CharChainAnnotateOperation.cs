using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Gve.Text;

/// <summary>
/// Annotate operation for a chain of characters. This operation does not
/// affect the text but just adds features to the selected range of nodes.
/// Arguments: AT, RUN.
/// </summary>
/// <seealso cref="CharChainOperation" />
public sealed class CharChainAnnotateOperation : CharChainOperation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CharChainAnnotateOperation"/>
    /// class.
    /// </summary>
    public CharChainAnnotateOperation() : base(OperationType.Annotate)
    {
    }

    /// <summary>
    /// Executes this operation on the specified context.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <exception cref="ArgumentNullException">context</exception>
    public override void Execute(ChainOperationContext<char> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // get tags
        (string inputTag, string outputTag) = GetExecutionTags(context);

        // get target nodes: do this before changing the chain, so that it is
        // not affected when they are not found
        IList<ChainNode<char>> nodes = GetAnnotatedNodes(context, inputTag);

        // clone version
        context.Chain.AddVersion(inputTag, outputTag);

        // add features to context
        AddNodeTraceFeatures(inputTag, outputTag, false, nodes, context);

        UpdateContext(context, inputTag, outputTag, nodes, nodes);

        AddNodeTraceFeatures(inputTag, outputTag, true, nodes, context);
    }

    /// <summary>
    /// Gets the nodes targeted by this annotation. If the target range is
    /// no longer present in <paramref name="inputTag"/> (e.g. a later
    /// operation replaced or deleted it), this backtracks through ancestor
    /// versions -- the input of <paramref name="inputTag"/>, and so on, up
    /// to the base version -- until the whole range can be followed. This
    /// lets an annotation still target text that is no longer part of the
    /// current version, which is useful e.g. to attach visualization-only
    /// features (such as an underline) to text that was later rewritten.
    /// </summary>
    /// <remarks>Ancestors are only read: their links must not be copied into
    /// the output version, because they would compete with those of its own
    /// path as soon as another operation changes it, thus resurrecting old
    /// text or creating circular paths.</remarks>
    /// <param name="context">The context.</param>
    /// <param name="inputTag">The input tag.</param>
    /// <returns>Target node(s).</returns>
    /// <exception cref="InvalidOperationException">Nodes not found even
    /// after backtracking to the base version.</exception>
    private IList<ChainNode<char>> GetAnnotatedNodes(
        ChainOperationContext<char> context, string inputTag)
    {
        try
        {
            return GetReferenceNodes(context.Chain, inputTag);
        }
        catch (InvalidOperationException)
        {
            // an index refers to the text of the input version only, and a
            // missing node is missing everywhere
            ChainNode<char>? first = AtAsIndex
                ? null : context.Chain.FindNode(At);
            if (first == null) throw;

            // a single node needs no path to be followed
            if (Run < 2) return [first];

            List<string> tags = [inputTag];
            string? ancestorTag = inputTag;
            int stepIndex = context.Steps.Count;
            while ((ancestorTag = GetAncestorTag(context, ancestorTag,
                ref stepIndex)) != null)
            {
                tags.Add(ancestorTag);
                IList<ChainNode<char>>? nodes = FollowNodes(
                    context.Chain, tags, first);
                if (nodes != null) return nodes;
            }
            throw;
        }
    }

    /// <summary>
    /// Gets <see cref="CharChainOperation.Run"/> nodes starting from
    /// <paramref name="first"/>, moving to the next node via the link from
    /// the first of the specified versions having one.
    /// </summary>
    /// <param name="chain">The chain.</param>
    /// <param name="tags">The version tags, in order of precedence.</param>
    /// <param name="first">The first node.</param>
    /// <returns>Nodes, or null if there are not enough nodes.</returns>
    private List<ChainNode<char>>? FollowNodes(Chain<char> chain,
        List<string> tags, ChainNode<char> first)
    {
        List<ChainNode<char>> nodes = [first];
        while (nodes.Count < Run)
        {
            ChainNode<char>? next = tags
                .Select(t => chain.GetNodeNextLink(t, nodes[^1]))
                .FirstOrDefault(l => l != null)?.Target;
            if (next == null) return null;
            nodes.Add(next);
        }
        return nodes;
    }

    /// <summary>
    /// Gets the input tag of the step which produced <paramref name="tag"/>
    /// as its output, i.e. the version <paramref name="tag"/> was edited
    /// from. Only the steps before <paramref name="stepIndex"/> are searched:
    /// as this is updated to the index of the step found, backtracking always
    /// goes back in time and thus ends, even when a version was changed in
    /// place (so that its step has the same input and output tags).
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="tag">The tag.</param>
    /// <param name="stepIndex">The index of the step to start before; it is
    /// updated to the index of the step found.</param>
    /// <returns>The ancestor tag, or null if <paramref name="tag"/> is the
    /// base version or was not produced by any tracked step.</returns>
    private static string? GetAncestorTag(ChainOperationContext<char> context,
        string tag, ref int stepIndex)
    {
        for (int i = stepIndex - 1; i >= 0; i--)
        {
            if (context.Steps[i].OutputTag == tag)
            {
                stepIndex = i;
                return context.Steps[i].InputTag;
            }
        }
        return null;
    }

    /// <summary>
    /// Parses the operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Operation.</returns>
    /// <exception cref="ArgumentNullException"></exception>
    /// <exception cref="OperationParseException">Invalid text.</exception>
    internal static CharChainAnnotateOperation ParseOperation(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        CharChainAnnotateOperation op = new();
        // AT RUN
        ParseHeadAndTail(text, op);

        return op;
    }

    /// <summary>
    /// Converts to string.
    /// </summary>
    /// <returns>
    /// A <see cref="string" /> that represents this instance.
    /// </returns>
    public override string ToString()
    {
        StringBuilder sb = new();
        AppendHead(sb);
        AppendTail(sb);
        return sb.ToString();
    }
}

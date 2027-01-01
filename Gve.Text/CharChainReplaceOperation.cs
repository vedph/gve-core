using System;
using System.Collections.Generic;
using System.Text;

namespace Gve.Text;

/// <summary>
/// A replace operation for a chain of characters.
/// </summary>
/// <seealso cref="CharChainOperation" />
public sealed class CharChainReplaceOperation : CharChainOperation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CharChainReplaceOperation"/>
    /// class.
    /// </summary>
    public CharChainReplaceOperation() : base(OperationType.Replace)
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

        // get target nodes
        IList<ChainNode<char>> nodes = GetReferenceNodes(context.Chain, inputTag);

        // add trace features to nodes before executing the operation
        AddNodeTraceFeatures(inputTag, outputTag, false, nodes, context);

        // replace nodes (replacing with nothing is deleting)
        List<ChainNode<char>> addedNodes = GetNodesFrom(Value ?? "");
        EnsureExecuted(context.Chain.ReplaceRange(inputTag, outputTag,
            nodes[0], nodes[^1], addedNodes));

        // add to each added node an opid feature with the value equal to the
        // ID of this operation. Do not get these nodes from the output
        // version, as when changed in place it might include other nodes
        // having it as their source
        OperationFeature opId = new(OPID_KEY, Id, FeatureSetPolicy.Single);
        foreach (ChainNode<char> node in addedNodes)
            context.UpdateNodeFeatures(opId, outputTag, node);

        // update context metadata
        UpdateContext(context, inputTag, outputTag, nodes, addedNodes);

        // add trace features to nodes after executing the operation
        AddNodeTraceFeatures(inputTag, outputTag, true, addedNodes, context);
    }

    /// <summary>
    /// Parses the specified text representing a replace operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Operation.</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    internal static CharChainReplaceOperation ParseOperation(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        CharChainReplaceOperation op = new();

        ParseHeadAndTail(text, op, hasValue: true);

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
        sb.Append('"').Append(EscapeValue(Value ?? "")).Append('"');
        AppendTail(sb);
        return sb.ToString();
    }
}

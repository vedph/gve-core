using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gve.Text;

/// <summary>
/// Swap operation for a chain of characters.
/// </summary>
/// <seealso cref="CharChainOperation" />
public sealed class CharChainSwapOperation : CharChainOperation,
    IHasToArgument
{
    /// <summary>
    /// Gets or sets a value indicating whether <see cref="To"/> refers to
    /// an index rather than a chain node ID.
    /// </summary>
    public bool ToAsIndex { get; set; }

    /// <summary>
    /// Gets or sets the reference position.
    /// </summary>
    public int To { get; set; }

    /// <summary>
    /// Gets or sets the run of characters from <see cref="To"/>.
    /// </summary>
    public int ToRun { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="CharChainSwapOperation"/>
    /// class.
    /// </summary>
    public CharChainSwapOperation() : base(OperationType.Swap)
    {
        ToRun = 1;
    }

    /// <summary>
    /// Executes this operation on the specified context.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <exception cref="ArgumentNullException">context</exception>
    /// <exception cref="InvalidOperationException">non-zero run</exception>
    public override void Execute(ChainOperationContext<char> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // get tags
        (string inputTag, string outputTag) = GetExecutionTags(context);

        // get target nodes
        IList<ChainNode<char>> nodes = GetReferenceNodes(context.Chain, inputTag);

        // get to target nodes
        IList<ChainNode<char>> toNodes = GetReferenceNodes(context.Chain, inputTag,
            To, ToRun, ToAsIndex);
        if (nodes.Intersect(toNodes).Any())
        {
            throw new InvalidOperationException(
                "The swapped texts overlap: " + ToString());
        }

        // add trace features to segments before execution
        AddNodeTraceFeatures(inputTag, outputTag, false, nodes, context);
        AddNodeTraceFeatures(inputTag, outputTag, false, toNodes, context, true);

        EnsureExecuted(context.Chain.SwapRanges(inputTag, outputTag,
            nodes[0], nodes[^1],
            toNodes[0], toNodes[^1]));

        // update context metadata. The target nodes must not be searched
        // again, as their indexes change when swapping in place
        UpdateContext(context, inputTag, outputTag, nodes,
            [.. nodes, .. toNodes]);

        // add trace features to segments after execution
        AddNodeTraceFeatures(inputTag, outputTag, true, nodes, context, true);
        AddNodeTraceFeatures(inputTag, outputTag, true, toNodes, context);
    }

    /// <summary>
    /// Parses the operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Operation.</returns>
    /// <exception cref="ArgumentNullException"></exception>
    /// <exception cref="OperationParseException">Invalid text.</exception>
    internal static CharChainSwapOperation ParseOperation(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        CharChainSwapOperation op = new();
        // AT RUN, then [@]TO[xTORUN] consumed right after the head so that
        // a leading @ in TO is not mistaken for the tail's @GROUP marker
        ParseHeadAndTail(text, op, afterHead =>
        {
            Match m = ToRunRegex().Match(afterHead);
            if (!m.Success)
                throw new FormatException(
                    "Invalid TO locator (expected [@]TO[×TORUN])");
            op.ToAsIndex = m.Groups["tox"].Success;
            op.To = int.Parse(m.Groups["to"].Value, CultureInfo.InvariantCulture);
            op.ToRun = m.Groups["torun"].Length > 0
                ? int.Parse(m.Groups["torun"].Value, CultureInfo.InvariantCulture)
                : 1;
            return m.Length;
        });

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
        // TO
        if (ToAsIndex) sb.Append('@');
        sb.Append(To);
        sb.Append('x').Append(ToRun);
        AppendTail(sb);
        return sb.ToString();
    }
}

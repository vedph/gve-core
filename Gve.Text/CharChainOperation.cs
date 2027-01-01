using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gve.Text;

/// <summary>
/// Base class for operations on a <see cref="Chain{T}"/>.
/// </summary>
/// <seealso cref="OperationMetadata" />
/// <remarks>
/// Initializes a new instance of the <see cref="CharChainOperation"/> class.
/// </remarks>
/// <param name="type">The operation type.</param>
public abstract partial class CharChainOperation(OperationType type) :
    OperationMetadata(type)
{
    /// <summary>
    /// Gets or sets the input version tag for this operation. If null,
    /// the default tag (=the tag of the last operation executed on the context)
    /// is used.
    /// </summary>
    public string? InputTag { get; set; }

    /// <summary>
    /// Gets or sets the output version tag for this operation. If null,
    /// a value will be automatically generated from the input tag if this
    /// ends with digits; else, it will be equal to the input tag.
    /// </summary>
    public string? OutputTag { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="At"/> refers to
    /// an index rather than a chain node ID.
    /// </summary>
    public bool AtAsIndex { get; set; }

    /// <summary>
    /// Gets or sets the ordinal character number to start at.
    /// </summary>
    public int At { get; set; } = 1;

    /// <summary>
    /// Gets or sets the run of characters to include from <see cref="At"/>.
    /// </summary>
    public int Run { get; set; } = 1;

    /// <summary>
    /// Gets the value argument for this operation. This is the primary argument,
    /// whose meaning varies depending on the operation type.
    /// </summary>
    public string? Value { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether trace features should not be
    /// added.
    /// </summary>
    public bool NoTraceFeatures { get; set; }

    [GeneratedRegex(@"^(?<tox>@)?(?<to>[0-9]+)")]
    protected static partial Regex ToRegex();

    // [@]to [torun]
    [GeneratedRegex(@"^(?<tox>@)?(?<to>[0-9]+)(?:[×x](?<torun>[0-9]+))?")]
    protected static partial Regex ToRunRegex();

    // [([it]:[ot])] [@]at, [run], op where it=input tag and ot=output tag
    [GeneratedRegex(@"^(?:\((?<it>[^:)]+)?:(?<ot>[^)]+)?\)\s*)?(?<atx>@)?(?<at>[0-9]+)(?:[×x](?<run>[0-9]+))?(?<op>=|-|\+\[|\+\]|>\[|>\]|<>|:)")]
    private static partial Regex HeadRegex();

    // [rank], [group], [feats]
    [GeneratedRegex(
        @"(?:\s*\^(?<rank>[0-9]+))?(?:\s*@(?<group>[^[\s]+))?(?:\s*\[(?<feats>(?:[^]]|""[^""]*"")*)\])?$")]
    private static partial Regex TailRegex();

    // operation feature (names cannot contain whitespace, so that flag-like
    // features like [!a !b] are correctly split)
    [GeneratedRegex(@"\s*(?:[^\s:=]+)(?:(?:=|:=|==)(?:(?:""(?:[^""\\]|\\.)*"")|(?:[^\s]+)))?")]
    private static partial Regex FeatureRegex();

    // 1=operator
    [GeneratedRegex(@"^(?:\([^)]*\))?\s*@?[0-9x×]+(=|-|\+\[|\+\]|>\[|>\]|<>|:)")]
    protected static partial Regex LocOpRegex();

    /// <summary>
    /// Gets the input and output tags for this operation with relation to
    /// the received <paramref name="context"/>.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>Input and output tags.</returns>
    /// <exception cref="ArgumentNullException">context</exception>
    public (string inputTag, string outputTag) GetTags(
        ChainOperationContext<char> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string inputTag = InputTag ?? context.LastTag;
        string outputTag = OutputTag ?? GetNextTag(inputTag, context);
        return (inputTag, outputTag);
    }

    // a version emptied by an operation has no links, but it still exists
    private static bool HasVersion(ChainOperationContext<char> context,
        string tag) =>
        context.Chain.HasVersion(tag) ||
        context.Steps.Exists(s => s.OutputTag == tag);

    /// <summary>
    /// Gets the input and output tags for executing this operation in the
    /// received <paramref name="context"/>, like <see cref="GetTags"/>, but
    /// ensuring that the output version does not already exist (unless it
    /// is the input version itself, changed in place): writing into another
    /// existing version would merge two texts into a corrupt one.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>Input and output tags.</returns>
    /// <exception cref="ArgumentNullException">context</exception>
    /// <exception cref="InvalidOperationException">The output version
    /// already exists.</exception>
    protected (string inputTag, string outputTag) GetExecutionTags(
        ChainOperationContext<char> context)
    {
        (string inputTag, string outputTag) = GetTags(context);
        // an empty chain has no versions yet
        if (context.Chain.Nodes.Count > 0 && !HasVersion(context, inputTag))
        {
            throw new InvalidOperationException(
                $"The input version {inputTag} does not exist: " +
                ToString());
        }
        if (outputTag != inputTag && HasVersion(context, outputTag))
        {
            throw new InvalidOperationException(
                $"The output version {outputTag} already exists: " +
                ToString());
        }
        return (inputTag, outputTag);
    }

    /// <summary>
    /// Gets the nodes referenced by this operation in relation with the
    /// specified <paramref name="chain"/> and <paramref name="tag"/>.
    /// </summary>
    /// <param name="chain">The target chain.</param>
    /// <param name="tag">The version tag.</param>
    /// <param name="at">The optional value of node ID or index. If -1, the
    /// value of <see cref="At"/> will be used.</param>
    /// <param name="run">The optional run of characters to include from
    /// <paramref name="at"/>. If -1, the value of <see cref="Run"/> will be
    /// used.</param>
    /// <param name="atAsIndex">The optional value indicating whether
    /// <paramref name="at"/> refers to an index rather than a chain node ID.
    /// If null, the value of <see cref="AtAsIndex"/> will be used. This
    /// allows callers resolving a locator other than <see cref="At"/> (e.g.
    /// <c>To</c> in swap operations) to supply their own index/ID mode
    /// instead of inheriting <see cref="AtAsIndex"/>.</param>
    /// <returns>Target node(s).</returns>
    /// <exception cref="ArgumentNullException">chain or tag</exception>
    /// <exception cref="InvalidOperationException">Node not found</exception>
    protected IList<ChainNode<char>> GetReferenceNodes(
        Chain<char> chain, string tag, int at = -1, int run = -1,
        bool? atAsIndex = null)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(tag);

        bool asIndex = atAsIndex ?? AtAsIndex;
        if (at == -1) at = At;
        if (at == 0 && !asIndex)
        {
            // only an annotation can have no nodes
            return Type == OperationType.Annotate
                ? []
                : throw new InvalidOperationException(
                    "Node ID cannot be 0: " + ToString());
        }
        if (run == -1) run = Run;

        // find at node
        ChainNode<char> node = FindNode(chain, at, asIndex, tag) ??
            throw new InvalidOperationException(
                "Node not found for the specified AT: " + ToString());

        // a node found by its ID might belong to other versions only
        EnsureNodeInVersion(chain, tag, node);

        // get the nodes from run (if it is 1, or 0, which is used for
        // reference nodes, this is the node only)
        List<ChainNode<char>> nodes = chain.GetNodeRun(tag, node, run);
        if (nodes.Count < run)
        {
            throw new InvalidOperationException(
                "End node not found for the specified RUN: " + ToString());
        }

        return nodes;
    }

    private void EnsureNodeInVersion(Chain<char> chain, string tag,
        ChainNode<char> node)
    {
        if (!chain.IsNodeInVersion(node, tag))
        {
            throw new InvalidOperationException(
                $"Node {node} is not in version {tag}: {ToString()}");
        }
    }

    /// <summary>
    /// Gets the reference node of a move operation.
    /// </summary>
    /// <param name="chain">The chain.</param>
    /// <param name="tag">The input version tag.</param>
    /// <param name="to">The node ID or index.</param>
    /// <param name="toAsIndex">True if <paramref name="to"/> is an index.
    /// </param>
    /// <param name="nodes">The nodes to be moved.</param>
    /// <returns>Node.</returns>
    /// <exception cref="InvalidOperationException">node not found, or not in
    /// version, or being one of those to be moved.</exception>
    protected ChainNode<char> GetToNode(Chain<char> chain, string tag, int to,
        bool toAsIndex, IList<ChainNode<char>> nodes)
    {
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(nodes);

        ChainNode<char> node = FindNode(chain, to, toAsIndex, tag) ??
            throw new InvalidOperationException(
                "Node not found for the specified TO: " + ToString());
        EnsureNodeInVersion(chain, tag, node);
        if (nodes.Contains(node))
        {
            throw new InvalidOperationException(
                "The move target is inside the moved text: " + ToString());
        }
        return node;
    }

    /// <summary>
    /// Ensures that the chain executed this operation, so that a failure can
    /// never be ignored.
    /// </summary>
    /// <param name="executed">The result of the chain's method.</param>
    /// <exception cref="InvalidOperationException">not executed</exception>
    protected void EnsureExecuted(bool executed)
    {
        if (!executed)
        {
            throw new InvalidOperationException(
                "Operation not applicable: " + ToString());
        }
    }

    /// <summary>
    /// Gets the output tag from the input <paramref name="tag"/>.
    /// This is the input tag with a version number incremented by 1, when
    /// it ends with digits; else, it is the input tag unless empty; when empty,
    /// the next tag is <c>v0</c>. If the calculated tag is lower than or
    /// equal to the maximum tag number in the context, it is set to the maximum
    /// tag number + 1. This ensures that we don't overwrite existing versions.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="context">The context.</param>
    /// <returns>Tag.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    protected static string GetNextTag(string tag,
        ChainOperationContext<char> context)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // if tag is empty, return v0
        if (tag.Length == 0) return "v0";

        // if tag does not end with a digit, return it
        if (!char.IsAsciiDigit(tag[^1])) return tag;

        // parse the number represented by the last digit(s) in tag
        // and increment it
        int i = tag.Length - 1;
        while (i >= 0 && char.IsAsciiDigit(tag[i])) i--;

        // if next is lower than max, or the number is too big, set it to
        // max + 1
        int next = context.GetMaxTagNumber() + 1;
        if (ChainOperationContext<char>.TryGetTagNumber(tag, out int n) &&
            n + 1 > next)
        {
            next = n + 1;
        }

        return tag[..(i + 1)] + next;
    }

    /// <summary>
    /// Gets a new set of nodes representing <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Nodes.</returns>
    protected static List<ChainNode<char>> GetNodesFrom(string text)
    {
        return text.Select((c, _) =>
            new ChainNode<char>(c, $"{(char.IsWhiteSpace(c) ? '_' : c)}"))
            .ToList();
    }

    /// <summary>
    /// Parses the body string of an operation value. If the body is enclosed
    /// in double-quotes, the quotes are stripped and <c>\"</c> / <c>\\</c>
    /// escape sequences are resolved. Otherwise the body is returned as-is
    /// (unquoted single-char values are valid in the DSL).
    /// </summary>
    /// <param name="body">The raw body text.</param>
    /// <returns>Parsed value, or null when <paramref name="body"/> is empty.
    /// </returns>
    /// <exception cref="OperationParseException">Unterminated quoted value,
    /// or unexpected text after it.</exception>
    protected static string? ParseValueBody(string body) =>
        ParseValueBody(body ?? "", body ?? "", 0);

    /// <summary>
    /// Parses the body string of an operation value, as located at
    /// <paramref name="offset"/> in the full operation <paramref name="text"/>
    /// (used for error positions).
    /// </summary>
    private static string? ParseValueBody(string body, string text, int offset)
    {
        int start = 0;
        while (start < body.Length && char.IsWhiteSpace(body[start])) start++;
        string value = body.Trim();
        if (value.Length == 0) return null;

        // unquoted values are taken as they are
        if (value[0] != '"') return value;

        // quoted: find the closing quote, skipping escapes
        int pos = offset + start;
        int i = 1;
        while (i < value.Length && value[i] != '"')
            i += value[i] == '\\' && i + 1 < value.Length ? 2 : 1;

        if (i >= value.Length)
        {
            throw new OperationParseException("Unterminated quoted value",
                text, pos, value.Length);
        }
        if (i < value.Length - 1)
        {
            string rest = value[(i + 1)..];
            int lead = rest.Length - rest.TrimStart().Length;
            rest = rest.Trim();
            throw new OperationParseException(
                $"Unexpected text after quoted value: \"{rest}\"" +
                (rest.StartsWith(OperationSourceDsl.PREFIX)
                    ? " (sources must be preceded by a space)" : ""),
                text, pos + i + 1 + lead, rest.Length);
        }
        return UnescapeValue(value[1..i]);
    }

    private static string UnescapeValue(string value)
    {
        if (!value.Contains('\\')) return value;

        StringBuilder sb = new(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                char next = value[i + 1];
                if (next == '"' || next == '\\')
                {
                    sb.Append(next);
                    i++;
                }
                else
                {
                    sb.Append(value[i]);
                }
            }
            else
            {
                sb.Append(value[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Escapes <c>\</c> as <c>\\</c> and <c>"</c> as <c>\"</c> in
    /// <paramref name="value"/>, for embedding inside a quoted DSL value.
    /// </summary>
    protected static string EscapeValue(string value) =>
        value.Replace(@"\", @"\\").Replace("\"", "\\\"");

    /// <summary>
    /// Appends the head part of an operation to the specified string builder.
    /// The head is <c>(ITAG:OTAG)</c> (only when any of the tags is set),
    /// followed by ATxRUN (optionally preceded by @), followed by OP.
    /// </summary>
    /// <param name="sb">The target.</param>
    protected void AppendHead(StringBuilder sb)
    {
        if (!string.IsNullOrEmpty(InputTag) || !string.IsNullOrEmpty(OutputTag))
        {
            sb.Append('(').Append(InputTag).Append(':').Append(OutputTag)
              .Append(')');
        }
        if (AtAsIndex) sb.Append('@');
        sb.Append(At).Append('×').Append(Run).Append(TYPE_SYMBOLS[(int)Type]);
    }

    /// <summary>
    /// Appends the tail part of an operation to the specified string builder.
    /// The tail is <c>^RANK@GROUP [FEATS] $SOURCE...</c>, where each component
    /// is present only when set.
    /// </summary>
    /// <param name="sb">The target.</param>
    protected void AppendTail(StringBuilder sb)
    {
        // ^RANK@GROUP [NAME[=VALUE] or NAME[="VALUE"]]
        // (if NAME starts with !, remove it from the features)
        if (Rank != 0) sb.Append('^').Append(Rank);

        if (!string.IsNullOrEmpty(GroupId)) sb.Append('@').Append(GroupId);

        if (Features?.Count > 0)
            sb.Append(" [").AppendJoin(" ", Features).Append(']');

        // $ID:TYPE:RANK:NOTE for each source
        if (Sources != null)
        {
            foreach (OperationSource source in Sources)
            {
                sb.Append(' ');
                OperationSourceDsl.Append(sb, source);
            }
        }
    }

    /// <summary>
    /// Finds the start of the sources section in the specified text, i.e.
    /// the first <c>$</c> which is preceded by whitespace and is outside
    /// any quoted value or features brackets.
    /// </summary>
    /// <param name="text">The text to scan.</param>
    /// <returns>The index of the <c>$</c> or -1 if not found.</returns>
    private static int FindSourcesStart(string text)
    {
        bool inQuote = false;
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuote)
            {
                if (c == '\\') i++;
                else if (c == '"') inQuote = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    inQuote = true;
                    break;
                case '[':
                    depth++;
                    break;
                case ']':
                    if (depth > 0) depth--;
                    break;
                case OperationSourceDsl.PREFIX:
                    if (depth == 0 && i > 0 && char.IsWhiteSpace(text[i - 1]))
                        return i;
                    break;
            }
        }
        return -1;
    }

    private static int ParseNumber(string text, Group group, int offset,
        string name)
    {
        if (!int.TryParse(group.Value, NumberStyles.None,
            CultureInfo.InvariantCulture, out int n))
        {
            throw new OperationParseException(
                $"Invalid {name} \"{group.Value}\"",
                text, offset + group.Index, group.Length);
        }
        return n;
    }

    private static void ParseFeatures(string text, Group feats, int offset,
        CharChainOperation operation)
    {
        string content = feats.Value;
        int contentPos = offset + feats.Index;
        int last = 0;

        foreach (Match m in FeatureRegex().Matches(content))
        {
            CheckNoGap(text, content, last, m.Index, contentPos);

            string feature = m.Value.TrimStart();
            int featurePos = contentPos + m.Index + (m.Length - feature.Length);
            try
            {
                operation.Features.Add(OperationFeature.Parse(feature));
            }
            catch (FormatException)
            {
                throw new OperationParseException(
                    $"Invalid feature \"{feature}\"",
                    text, featurePos, feature.Length);
            }
            last = m.Index + m.Length;
        }
        CheckNoGap(text, content, last, content.Length, contentPos);
    }

    private static void CheckNoGap(string text, string content, int start,
        int end, int contentPos)
    {
        string gap = content[start..end];
        if (string.IsNullOrWhiteSpace(gap)) return;

        int lead = gap.Length - gap.TrimStart().Length;
        throw new OperationParseException(
            $"Invalid feature \"{gap.Trim()}\"",
            text, contentPos + start + lead, gap.Trim().Length);
    }

    /// <summary>
    /// Gets the operation type from the specified symbol.
    /// </summary>
    /// <param name="op">Operator symbol.</param>
    /// <returns>Type.</returns>
    /// <exception cref="FormatException">Invalid operation type.</exception>
    protected static OperationType GetOperationType(string op)
    {
        return op switch
        {
            "=" => OperationType.Replace,
            "-" => OperationType.Delete,
            "+[" => OperationType.AddBefore,
            "+]" => OperationType.AddAfter,
            ">[" => OperationType.MoveBefore,
            ">]" => OperationType.MoveAfter,
            "<>" => OperationType.Swap,
            ":" => OperationType.Annotate,
            _ => throw new FormatException($"Invalid operation type: {op}")
        };
    }

    private static string? GetOptionalArgValue(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        value = value.Trim();
        return value.Length == 0 ? null : value;
    }

    /// <summary>
    /// Parse head, body and tail parts of the specified text representing an
    /// operation, storing values into <paramref name="operation"/>.
    /// The full syntax is
    /// <c>(ITAG:OTAG)[@]AT×RUN OP [TO] [VALUE] ^RANK@GROUP [FEATS] $SOURCES</c>
    /// (see the DSL documentation for details). Any text which cannot be
    /// assigned to a component is reported as an error.
    /// </summary>
    /// <param name="text">Text.</param>
    /// <param name="operation">Target operation.</param>
    /// <param name="consumeExtra">An optional callback invoked with the
    /// substring immediately following the head (before any tail is
    /// extracted from it), which should parse and consume from its start
    /// whatever locator is specific to the operation type (e.g. the
    /// <c>[@]TO[xRUN]</c> coordinate of move/swap operations), returning
    /// the number of characters it consumed. This runs before tail
    /// extraction so that a leading <c>@</c> belonging to that locator is
    /// not mistaken for the <c>@GROUP</c> tail marker (which also starts
    /// with <c>@</c>). This can throw a <see cref="FormatException"/>,
    /// which gets wrapped into an <see cref="OperationParseException"/>
    /// located at the start of the extra text.</param>
    /// <param name="hasValue">True if the operation has a VALUE body (replace,
    /// add before/after): in this case the body is parsed and assigned to
    /// <see cref="Value"/>. When false, any body text is an error.</param>
    /// <returns>The body part of the text, i.e. whatever is left between
    /// the head (plus any text consumed by <paramref name="consumeExtra"/>)
    /// and the tail.</returns>
    /// <exception cref="ArgumentNullException">text or operation</exception>
    /// <exception cref="OperationParseException">Invalid text.</exception>
    protected static string ParseHeadAndTail(string text,
        CharChainOperation operation, Func<string, int>? consumeExtra = null,
        bool hasValue = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(operation);

        // head: (IT:OT) @ATxRUN or ATxRUN followed by OP
        Match head = HeadRegex().Match(text);
        if (!head.Success)
        {
            throw new OperationParseException(
                "Invalid operation head (expected [(ITAG:OTAG)][@]AT[×RUN] " +
                "followed by an operator)", text, 0, text.Length);
        }

        operation.InputTag = GetOptionalArgValue(head.Groups["it"].Value);
        operation.OutputTag = GetOptionalArgValue(head.Groups["ot"].Value);

        operation.AtAsIndex = head.Groups["atx"].Success;
        operation.At = ParseNumber(text, head.Groups["at"], 0, "AT");
        if (head.Groups["run"].Success)
            operation.Run = ParseNumber(text, head.Groups["run"], 0, "RUN");

        // let the caller consume any type-specific locator (e.g. TO) coming
        // right after the head, before the tail is extracted from what's
        // left; this avoids a leading @ in that locator being swallowed by
        // the tail's @GROUP marker
        string afterHead = text[head.Length..];
        int extraLength;
        try
        {
            extraLength = consumeExtra?.Invoke(afterHead) ?? 0;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException
            && ex is not OperationParseException)
        {
            throw new OperationParseException(ex.Message, text, head.Length,
                Math.Max(1, afterHead.Length));
        }

        int offset = head.Length + extraLength;
        string remainder = text[offset..].TrimEnd();

        // sources: $ID:TYPE:RANK:NOTE... at the end
        int sourcesStart = FindSourcesStart(remainder);
        if (sourcesStart > -1)
        {
            operation.Sources = OperationSourceDsl.ParseAll(text,
                offset + sourcesStart);
            remainder = remainder[..sourcesStart].TrimEnd();
        }

        // tail: ^RANK@GROUP [FEATS] (all optional, so this always matches)
        Match tail = TailRegex().Match(remainder);

        if (tail.Groups["rank"].Success)
        {
            Group rank = tail.Groups["rank"];
            if (!short.TryParse(rank.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out short n))
            {
                throw new OperationParseException(
                    $"Invalid RANK \"{rank.Value}\" (expected an integer " +
                    $"between 0 and {short.MaxValue})",
                    text, offset + rank.Index, rank.Length);
            }
            operation.Rank = n;
        }
        else
        {
            operation.Rank = 0;
        }
        operation.GroupId = GetOptionalArgValue(tail.Groups["group"].Value);

        if (tail.Groups["feats"].Success)
            ParseFeatures(text, tail.Groups["feats"], offset, operation);

        // body: text minus head, extra locator, tail, and sources
        string body = remainder[..^tail.Length];
        if (hasValue)
        {
            operation.Value = ParseValueBody(body, text, offset);
        }
        else if (!string.IsNullOrWhiteSpace(body))
        {
            int lead = body.Length - body.TrimStart().Length;
            string unexpected = body.Trim();
            throw new OperationParseException(
                $"Unexpected text \"{unexpected}\"" +
                (unexpected.Contains(OperationSourceDsl.PREFIX)
                    ? " (sources must be preceded by a space)" : ""),
                text, offset + lead, unexpected.Length);
        }
        return body;
    }

    /// <summary>
    /// Updates the <see cref="OperationMetadata.Features"/> of the specified
    /// <paramref name="context"/> from this operation.
    /// </summary>
    /// <param name="tag">The output tag of this operation.</param>
    /// <param name="context">The context to update.</param>
    /// <param name="targetNodes">The nodes to be used as targets for features.
    /// If not specified, these will be calculated from the operation's target
    /// range.</param>
    /// <remarks>The <see cref="OperationMetadata.Rank"/> property when not
    /// 0 is added as a unique feature; anyway, it can be overridden by another
    /// rank feature directly set in <see cref="OperationMetadata.Features"/>.
    /// </remarks>
    private void UpdateContextFeatures(string tag,
        ChainOperationContext<char> context,
        IList<ChainNode<char>>? targetNodes = null)
    {
        List<OperationFeature> sources = [..Features];

        // project rank as a unique feature
        if (Rank != 0)
        {
            sources.Add(new OperationFeature(RANK_KEY, $"{Rank}",
                FeatureSetPolicy.Single));
        }

        // project sources as features; if any sources existed, remove them
        // before adding the new ones
        int i = 0;
        foreach (OperationSource vs in Sources)
        {
            sources.Add(new OperationFeature(SOURCE_KEY, vs.ToString(),
                FeatureSetPolicy.SingleFirst,
                i == 0));
            i++;
        }

        // update the context's and/or nodes features
        context.UpdateFeatures(sources, tag,
            targetNodes ?? GetReferenceNodes(context.Chain, tag));
    }

    /// <summary>
    /// Finds the node having its ID or index equal to <paramref name="at"/>.
    /// </summary>
    /// <param name="chain">The chain.</param>
    /// <param name="at">The value of node ID or index.</param>
    /// <param name="atAsIndex">if set to <c>true</c>, <paramref name="at"/>
    /// represents an index rather than an ID.</param>
    /// <param name="tag">The tag defining the context for the index. This
    /// can be null when <paramref name="at"/> refers to an ID, which
    /// is not dependent on version tags.</param>
    /// <returns>Node, or null if not found.</returns>
    protected static ChainNode<char>? FindNode(Chain<char> chain, int at,
        bool atAsIndex = false, string? tag = null)
    {
        return atAsIndex
            ? chain.FindNodeByIndex(tag ?? "", at)
            : chain.FindNode(at);
    }

    /// <summary>
    /// Executes this operation on the specified context.
    /// </summary>
    /// <param name="context">The context.</param>
    public abstract void Execute(ChainOperationContext<char> context);

    private static string GetVersionString(ChainOperationContext<char> context,
        string tag) =>
        string.Concat(context.Chain.GetTagNodes(tag).Select(n => n.Data));

    /// <summary>
    /// Updates the context metadata after executing the operation.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="inputTag">The input tag.</param>
    /// <param name="outputTag">The output tag.</param>
    /// <param name="refNodes">The nodes referenced by the operation.</param>
    /// <param name="targetNodes">The nodes which should be the target of
    /// node-scoped features, if any.</param>
    protected void UpdateContext(ChainOperationContext<char> context,
        string inputTag, string outputTag,
        IList<ChainNode<char>> refNodes,
        IList<ChainNode<char>> targetNodes)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inputTag);
        ArgumentNullException.ThrowIfNull(outputTag);
        ArgumentNullException.ThrowIfNull(refNodes);
        ArgumentNullException.ThrowIfNull(targetNodes);

        // update the context's last tag
        context.LastTag = outputTag;

        // update the context's features
        context.CopyTaggedNodeFeatures(inputTag, outputTag);
        UpdateContextFeatures(outputTag, context, targetNodes);

        // snapshot global features for this version
        context.Chain.GlobalFeatures.Set(outputTag, context.Features);

        // add this operation to the context's steps
        context.Steps.Add(new ChainOperationContextStep(
            this, inputTag, outputTag,
            [.. refNodes.Select(n => n.Id)])
        {
            Result = GetVersionString(context, outputTag)
        });
    }

    /// <summary>
    /// Adds more operation-specific node trace features after the generic ones
    /// have been added. Called by <see cref="AddNodeTraceFeatures"/>.
    /// </summary>
    /// <param name="inputTag">The input tag.</param>
    /// <param name="outputTag">The output tag.</param>
    /// <param name="afterExecution">if set to <c>true</c> [after execution].</param>
    /// <param name="nodes">The nodes.</param>
    /// <param name="context">The context.</param>
    protected virtual void AddMoreNodeTraceFeatures(string inputTag,
        string outputTag, bool afterExecution, IList<ChainNode<char>> nodes,
        ChainOperationContext<char> context)
    {
    }

    /// <summary>
    /// Creates a new trace feature for this operation, with the specified
    /// name and optional ordinal number.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="inputTag">The input tag.</param>
    /// <param name="outputTag">The output tag.</param>
    /// <param name="ordinal">The optional ordinal number or 0 for no ordinal.
    /// </param>
    /// <returns>New feature.</returns>
    /// <exception cref="ArgumentNullException">name or inputTag or outputTag
    /// </exception>
    public OperationFeature NewTraceFeature(string name, string inputTag,
        string outputTag, int ordinal = 0)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(inputTag);
        ArgumentNullException.ThrowIfNull(outputTag);

        return new(name,
            ordinal == 0
                ? $"{Id} {inputTag}:{outputTag}"
                : $"{Id} {inputTag}:{outputTag} {ordinal}");
    }

    /// <summary>
    /// Creates a new trace feature for this operation, with the specified
    /// name and optional ordinal number.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="inputTag">The input tag.</param>
    /// <param name="outputTag">The output tag.</param>
    /// <param name="tail">The tail string.</param>
    /// <returns>New feature.</returns>
    /// <exception cref="ArgumentNullException">name or inputTag or outputTag
    /// </exception>
    public OperationFeature NewTraceFeature(string name, string inputTag,
        string outputTag, string tail)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(inputTag);
        ArgumentNullException.ThrowIfNull(outputTag);
        ArgumentNullException.ThrowIfNull(tail);

        return new(name,
            tail == null
                ? $"{Id} {inputTag}:{outputTag}"
                : $"{Id} {inputTag}:{outputTag} {tail}");
    }

    /// <summary>
    /// Adds segment in or out trace features to the specified nodes unless
    /// <see cref="NoTraceFeatures"/> is true. Additional features can be
    /// added at the end of this method by overriding
    /// <see cref="AddMoreNodeTraceFeatures"/>.
    /// </summary>
    /// <param name="inputTag">The input tag.</param>
    /// <param name="outputTag">The output tag.</param>
    /// <param name="afterExecution">if set to <c>true</c>, add the trace
    /// features designed to be added after the operation execution; else,
    /// add those designed to be added before the operation execution.</param>
    /// <param name="nodes">The nodes.</param>
    /// <param name="context">The context.</param>
    /// <param name="second">True to add features referring to the second of
    /// two segments. This is used only for swap.</param>
    protected void AddNodeTraceFeatures(string inputTag, string outputTag,
        bool afterExecution, IList<ChainNode<char>> nodes,
        ChainOperationContext<char> context, bool second = false)
    {
        ArgumentNullException.ThrowIfNull(inputTag);
        ArgumentNullException.ThrowIfNull(outputTag);
        ArgumentNullException.ThrowIfNull(nodes);

        if (NoTraceFeatures || nodes.Count == 0) return;

        // all the operations will add tracing features for the input/output
        // range defined by AT and RUN, except when RUN is 0 (=additions)
        string tag = afterExecution ? outputTag : inputTag;
        string name;
        if (second)
        {
            name = afterExecution
                ? OperationFeature.F_TRACE_SEG2_OUT
                : OperationFeature.F_TRACE_SEG2_IN;
        }
        else
        {
            name = afterExecution
                ? OperationFeature.F_TRACE_SEG_OUT
                : OperationFeature.F_TRACE_SEG_IN;
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            OperationFeature f = NewTraceFeature(
                name,
                inputTag, outputTag,
                i + 1);
            context.UpdateTraceFeatures(f, tag, nodes[i]);
        }

        AddMoreNodeTraceFeatures(inputTag, outputTag, afterExecution, nodes,
            context);
    }

    /// <summary>
    /// Parses the specified text representing an operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Operation.</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    /// <exception cref="OperationParseException">Parsing error. This is
    /// a <see cref="FormatException"/> carrying the error's location in
    /// <paramref name="text"/>.</exception>
    public static O Parse<O>(string text) where O : CharChainOperation
    {
        ArgumentNullException.ThrowIfNull(text);

        Match m = LocOpRegex().Match(text);
        if (!m.Success)
        {
            throw new OperationParseException(
                "Invalid operation (expected [(ITAG:OTAG)][@]AT[×RUN] " +
                "followed by an operator among " +
                string.Join(" ", TYPE_SYMBOLS) + ")",
                text, 0, text.Length);
        }

        OperationType type = GetOperationType(m.Groups[1].Value);
        return type switch
        {
            OperationType.Replace
                => (CharChainReplaceOperation.ParseOperation(text) as O)!,
            OperationType.AddBefore
                => (CharChainAddBeforeOperation.ParseOperation(text) as O)!,
            OperationType.AddAfter
                => (CharChainAddAfterOperation.ParseOperation(text) as O)!,
            OperationType.MoveBefore
                => (CharChainMoveBeforeOperation.ParseOperation(text) as O)!,
            OperationType.MoveAfter
                => (CharChainMoveAfterOperation.ParseOperation(text) as O)!,
            OperationType.Swap
                => (CharChainSwapOperation.ParseOperation(text) as O)!,
            OperationType.Delete
                => (CharChainDeleteOperation.ParseOperation(text) as O)!,
            OperationType.Annotate
                => (CharChainAnnotateOperation.ParseOperation(text) as O)!,
            _ => throw new FormatException(
                $"Invalid operation type: {GetOperationType(text)}")
        };
    }

    /// <summary>
    /// Parses the specified multi-line text, where each non-blank line
    /// represents an operation. Lines can be delimited by LF or CRLF.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Operations, in their order.</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    /// <exception cref="OperationParseException">Parsing error, with its
    /// <see cref="OperationParseException.Line"/> set to the 1-based number
    /// of the line containing the error.</exception>
    public static IList<CharChainOperation> ParseLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<CharChainOperation> operations = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                operations.Add(Parse<CharChainOperation>(line));
            }
            catch (OperationParseException ex)
            {
                throw new OperationParseException(ex.Reason, ex.Text,
                    ex.Position, ex.Length, i + 1);
            }
        }
        return operations;
    }

    /// <summary>
    /// Tries to parsing the specified text representing an operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="operation">The parsed operation.</param>
    /// <returns>True if success.</returns>
    /// <exception cref="ArgumentNullException">text</exception>
    public static bool TryParse<O>(string text, out O? operation)
        where O : CharChainOperation
    {
        ArgumentNullException.ThrowIfNull(text);

        try
        {
            operation = Parse<O>(text);
            return true;
        }
        catch (FormatException ex)
        {
            Debug.WriteLine(ex.ToString());
            operation = null;
            return false;
        }
    }

    /// <summary>
    /// Converts to string.
    /// </summary>
    /// <returns>
    /// A <see cref="string" /> that represents this instance.
    /// </returns>
    public override string ToString()
    {
        return $"{(AtAsIndex ? "@" : "")}{At}x{Run}" +
            TYPE_SYMBOLS[(int)Type] + Value;
    }
}

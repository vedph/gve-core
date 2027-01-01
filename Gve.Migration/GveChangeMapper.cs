using Fusi.Tools;
using Fusi.Tools.Data;
using Gve.Text;
using Proteus.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Gve.Migration;

/// <summary>
/// The type of a <see cref="GveChange"/>.
/// </summary>
public enum GveChangeType
{
    /// <summary>A deletion followed by the text which replaced it.</summary>
    Substitution,

    /// <summary>A deleted text.</summary>
    Deletion,

    /// <summary>An added text.</summary>
    Insertion
}

/// <summary>
/// A change made by an operation on a range of segments.
/// </summary>
internal sealed class GveChange(GveChangeType type, string operationId,
    int order, int start, int end)
{
    /// <summary>
    /// Gets the type.
    /// </summary>
    public GveChangeType Type { get; } = type;

    /// <summary>
    /// Gets the ID of the operation.
    /// </summary>
    public string OperationId { get; } = operationId;

    /// <summary>
    /// Gets the ordinal of the operation.
    /// </summary>
    public int Order { get; } = order;

    /// <summary>
    /// Gets the index of the first segment.
    /// </summary>
    public int Start { get; } = start;

    /// <summary>
    /// Gets or sets the index past the last segment.
    /// </summary>
    public int End { get; set; } = end;

    /// <summary>
    /// Converts to string.
    /// </summary>
    /// <returns>String.</returns>
    public override string ToString() =>
        $"{Type} {OperationId} [{Start},{End})";
}

/// <summary>
/// Finds the changes affecting each segment in the linear tree of a version,
/// using the operation IDs in the marks added by
/// <see cref="GveTextTreeBuilder"/>.
/// </summary>
internal sealed class GveChangeMapper
{
    private sealed record Segment(string? DelId, int DelOrder,
        string? InsId, int InsOrder);

    private readonly Dictionary<string, int> _orders = [];
    private readonly Dictionary<string, OperationType> _types = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GveChangeMapper"/> class.
    /// </summary>
    /// <param name="operations">The operations in their order.</param>
    public GveChangeMapper(IEnumerable<CharChainOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);

        foreach (CharChainOperation operation in operations)
        {
            if (_orders.TryAdd(operation.Id, _orders.Count))
                _types[operation.Id] = operation.Type;
        }
    }

    private int GetOrder(string? id)
    {
        if (id == null) return -1;
        if (!_orders.TryGetValue(id, out int order))
        {
            // unknown operations come last
            order = _orders.Count;
            _orders[id] = order;
        }
        return order;
    }

    private static string? GetOperationId(StringPair? feature)
    {
        if (string.IsNullOrEmpty(feature?.Value)) return null;
        int i = feature.Value.IndexOf(' ');
        return i == -1 ? feature.Value : feature.Value[..i];
    }

    private Segment GetSegment(TreeNode<ExportedSegment> node)
    {
        List<StringPair> features = node.Data?.Features ?? [];
        string? delId = GetOperationId(features.Find(
            f => f.Name == OperationFeature.F_TRACE_DELETED));

        string? insId = GetOperationId(features.Find(
            f => f.Name is OperationFeature.F_TRACE_SEG_OUT
                or OperationFeature.F_TRACE_SEG2_OUT));

        return new Segment(delId, GetOrder(delId), insId, GetOrder(insId));
    }

    /// <summary>
    /// Finds the ranges of segments changed by the same operation.
    /// </summary>
    /// <param name="segments">The segments.</param>
    /// <param name="type">The change type: deletion or insertion.</param>
    /// <returns>Changes.</returns>
    private static List<GveChange> GetChanges(IList<Segment> segments,
        GveChangeType type)
    {
        bool deletion = type == GveChangeType.Deletion;
        List<GveChange> changes = [];

        // the last change for each operation: an operation has two of them
        // when it is a swap
        Dictionary<string, GveChange> last = [];

        for (int i = 0; i < segments.Count; i++)
        {
            string? id = deletion ? segments[i].DelId : segments[i].InsId;
            if (id == null) continue;
            int order = deletion ? segments[i].DelOrder : segments[i].InsOrder;

            // extend the last change up to this segment if all the segments
            // between them are inside it, i.e. they had already been deleted
            // (for a deletion), or were added later (for an insertion)
            if (last.TryGetValue(id, out GveChange? change))
            {
                int j = change.End;
                while (j < i && (deletion
                    ? segments[j].DelId != null && segments[j].DelOrder < order
                    : segments[j].InsOrder > order))
                {
                    j++;
                }
                if (j == i)
                {
                    change.End = i + 1;
                    continue;
                }
            }

            change = new GveChange(type, id, order, i, i + 1);
            last[id] = change;
            changes.Add(change);
        }
        return changes;
    }

    /// <summary>
    /// Restricts a deletion to the range between its first and last segments
    /// deleted by its operation, or a substitution to the range starting with
    /// the first of them.
    /// </summary>
    /// <returns>Change, or null if there are no such segments.</returns>
    private static GveChange? Trim(IList<Segment> segments, GveChange change)
    {
        int start = change.Start, end = change.End;
        while (start < end && segments[start].DelId != change.OperationId)
            start++;
        if (change.Type == GveChangeType.Deletion)
        {
            while (end > start && segments[end - 1].DelId != change.OperationId)
                end--;
        }
        return start == end ? null : new GveChange(
            change.Type, change.OperationId, change.Order, start, end);
    }

    /// <summary>
    /// Splits the changes which partially overlap with those of previous
    /// operations, so that any two changes are either one inside the other,
    /// or fully separated. The older changes are left intact.
    /// </summary>
    /// <param name="segments">The segments.</param>
    /// <param name="changes">The changes.</param>
    /// <returns>Changes.</returns>
    private static List<GveChange> SplitOverlaps(
        IList<Segment> segments, List<GveChange> changes)
    {
        List<GveChange> result = [];
        foreach (GveChange change in changes.OrderBy(c => c.Order)
            .ThenBy(c => c.Type))
        {
            Stack<GveChange> pending = new([change]);
            while (pending.Count > 0)
            {
                GveChange? c = pending.Pop();

                // once split, a deletion might start or end with segments
                // which had already been deleted by others; and so might
                // start the substitution including it
                if (c.Type != GveChangeType.Insertion)
                {
                    c = Trim(segments, c);
                    if (c == null) continue;
                }

                GveChange? other = result.Find(r =>
                    (r.Start < c.Start && c.Start < r.End && r.End < c.End) ||
                    (c.Start < r.Start && r.Start < c.End && c.End < r.End));
                if (other == null)
                {
                    result.Add(c);
                    continue;
                }
                int cut = other.Start > c.Start ? other.Start : other.End;
                pending.Push(new GveChange(c.Type, c.OperationId, c.Order,
                    cut, c.End));
                pending.Push(new GveChange(c.Type, c.OperationId, c.Order,
                    c.Start, cut));
            }
        }
        return result;
    }

    /// <summary>
    /// Finds the changes affecting each of the specified nodes.
    /// </summary>
    /// <param name="nodes">The nodes of the linear tree of a version, in
    /// their order and without its root.</param>
    /// <returns>For each node, the changes including it, from the outermost
    /// to the innermost. Changes never partially overlap.</returns>
    public IList<GveChange>[] Map(IList<TreeNode<ExportedSegment>> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);

        List<Segment> segments = [.. nodes.Select(GetSegment)];
        List<GveChange> deletions = GetChanges(segments, GveChangeType.Deletion);
        List<GveChange> insertions = GetChanges(segments,
            GveChangeType.Insertion);

        // pair each deletion with the insertion following it when they belong
        // to the same operation. Start from the last operations: when they
        // replaced a part of the text inserted by a previous one, they are
        // included in that insertion
        Dictionary<(string, int), GveChange> insertionsByStart =
            insertions.ToDictionary(c => (c.OperationId, c.Start));
        ILookup<string, GveChange> deletionsById =
            deletions.ToLookup(c => c.OperationId);
        List<GveChange> substitutions = [];

        foreach (IGrouping<int, GveChange> group in insertions
            .GroupBy(c => c.Order).OrderByDescending(g => g.Key))
        {
            foreach (GveChange insertion in group)
            {
                foreach (GveChange inner in substitutions
                    .Where(s => s.Order > insertion.Order)
                    .OrderBy(s => s.Start))
                {
                    if (inner.Start >= insertion.Start
                        && inner.Start < insertion.End
                        && GetDeletionEnd(inner) <= insertion.End
                        && inner.End > insertion.End)
                    {
                        insertion.End = inner.End;
                    }
                }
            }

            string id = group.First().OperationId;
            if (_types.GetValueOrDefault(id) is not
                (OperationType.Replace or OperationType.Swap))
            {
                continue;
            }
            foreach (GveChange deletion in deletionsById[id])
            {
                if (insertionsByStart.TryGetValue((id, deletion.End),
                    out GveChange? insertion))
                {
                    substitutions.Add(new GveChange(GveChangeType.Substitution,
                        id, deletion.Order, deletion.Start, insertion.End));
                }
            }
        }

        int GetDeletionEnd(GveChange substitution) =>
            deletionsById[substitution.OperationId]
                .First(d => d.Start == substitution.Start).End;

        // get the length of text before each segment
        int[] offsets = new int[nodes.Count + 1];
        for (int i = 0; i < nodes.Count; i++)
            offsets[i + 1] = offsets[i] + (nodes[i].Data?.Text?.Length ?? 0);

        // longer changes include the shorter ones; when they have the same
        // length, the older one includes the newer one
        IList<GveChange>[] result = new IList<GveChange>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) result[i] = [];

        foreach (GveChange change in SplitOverlaps(segments,
            [.. substitutions, .. deletions, .. insertions])
            .OrderByDescending(c => offsets[c.End] - offsets[c.Start])
            .ThenBy(c => c.Order)
            .ThenBy(c => c.Type)
            .ThenBy(c => c.Start))
        {
            for (int i = change.Start; i < change.End; i++)
                result[i].Add(change);
        }
        return result;
    }
}

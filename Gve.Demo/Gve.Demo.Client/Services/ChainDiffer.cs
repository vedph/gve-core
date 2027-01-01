using Gve.Text;

namespace Gve.Demo.Client.Services;

/// <summary>
/// The type of a <see cref="DiffSegment"/>.
/// </summary>
public enum DiffKind
{
    /// <summary>Present in both versions.</summary>
    Equal = 0,

    /// <summary>Only present in the new version, or at a new place.</summary>
    Added,

    /// <summary>Only present in the old version, or at an old place.</summary>
    Removed
}

/// <summary>
/// A segment in the comparison of two versions.
/// </summary>
/// <param name="Kind">The segment's kind.</param>
/// <param name="Nodes">The segment's nodes.</param>
/// <param name="IsMoved">True if an added or removed segment is not really
/// new or deleted, because its nodes are present in both the versions, but
/// at different places.</param>
/// <param name="IsReferenced">True if the segment's nodes are among those
/// to be marked.</param>
public sealed record DiffSegment(DiffKind Kind,
    IReadOnlyList<ChainNode<char>> Nodes, bool IsMoved, bool IsReferenced);

/// <summary>
/// Versions comparer. Rather than comparing the texts, this compares the
/// identities of the chain nodes, so that the result is the real difference
/// between two paths in the chain, and moved nodes can be detected.
/// </summary>
public static class ChainDiffer
{
    /// <summary>
    /// Gets the positions of the longest strictly increasing subsequence
    /// of the received values. As each node occurs at most once in a path,
    /// this is equivalent to the longest common subsequence of two paths,
    /// but requires O(N log N) time only.
    /// </summary>
    private static HashSet<int> GetIncreasingPositions(int[] values)
    {
        int[] previous = new int[values.Length];
        List<int> tails = [];

        for (int i = 0; i < values.Length; i++)
        {
            previous[i] = -1;
            if (values[i] < 0) continue;

            int lo = 0, hi = tails.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (values[tails[mid]] < values[i]) lo = mid + 1;
                else hi = mid;
            }
            if (lo > 0) previous[i] = tails[lo - 1];
            if (lo == tails.Count) tails.Add(i);
            else tails[lo] = i;
        }

        HashSet<int> positions = [];
        int p = tails.Count > 0 ? tails[^1] : -1;
        while (p > -1)
        {
            positions.Add(p);
            p = previous[p];
        }
        return positions;
    }

    /// <summary>
    /// Compares two versions.
    /// </summary>
    /// <param name="oldNodes">The nodes of the old version.</param>
    /// <param name="newNodes">The nodes of the new version.</param>
    /// <param name="markedIds">The optional IDs of the nodes to mark as
    /// referenced.</param>
    /// <returns>Segments.</returns>
    /// <exception cref="ArgumentNullException">oldNodes or newNodes
    /// </exception>
    public static IReadOnlyList<DiffSegment> Compare(
        IReadOnlyList<ChainNode<char>> oldNodes,
        IReadOnlyList<ChainNode<char>> newNodes,
        IReadOnlySet<int>? markedIds = null)
    {
        ArgumentNullException.ThrowIfNull(oldNodes);
        ArgumentNullException.ThrowIfNull(newNodes);

        Dictionary<int, int> oldIndexes = [];
        for (int i = 0; i < oldNodes.Count; i++)
            oldIndexes[oldNodes[i].Id] = i;
        HashSet<int> newIds = [.. newNodes.Select(n => n.Id)];

        int[] values = [.. newNodes.Select(
            n => oldIndexes.TryGetValue(n.Id, out int i) ? i : -1)];
        HashSet<int> common = GetIncreasingPositions(values);

        List<DiffSegment> segments = [];
        List<ChainNode<char>> run = [];
        (DiffKind Kind, bool Moved, bool Ref) state = default;

        int oldIndex = 0;
        for (int i = 0; i < newNodes.Count; i++)
        {
            if (common.Contains(i))
            {
                while (oldIndex < values[i]) AddRemoved(oldNodes[oldIndex++]);
                oldIndex++;
                Add(newNodes[i], DiffKind.Equal, false);
            }
            else
            {
                // at a replacement show removed nodes before added ones
                while (oldIndex < oldNodes.Count &&
                    !newIds.Contains(oldNodes[oldIndex].Id))
                {
                    AddRemoved(oldNodes[oldIndex++]);
                }
                Add(newNodes[i], DiffKind.Added, values[i] > -1);
            }
        }
        while (oldIndex < oldNodes.Count) AddRemoved(oldNodes[oldIndex++]);
        Flush();
        return segments;

        void AddRemoved(ChainNode<char> node) =>
            Add(node, DiffKind.Removed, newIds.Contains(node.Id));

        void Add(ChainNode<char> node, DiffKind kind, bool moved)
        {
            (DiffKind, bool, bool) next =
                (kind, moved, markedIds?.Contains(node.Id) == true);
            if (next != state) Flush();
            state = next;
            run.Add(node);
        }

        void Flush()
        {
            if (run.Count == 0) return;
            segments.Add(new DiffSegment(state.Kind, run, state.Moved,
                state.Ref));
            run = [];
        }
    }
}

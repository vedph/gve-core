using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Gve.Text;

/// <summary>
/// A chain data structure. This data structure consists of a linear sequence
/// of nodes, each connected to the previous and the next node by a link.
/// Additionally, each link has a version tag, which adds the dimension of time
/// to this structure. Internally, this structure collects nodes and links,
/// and once they are added, they cannot be removed (unless we are using a
/// single version). Any modification is done by adding new nodes and links,
/// which connect or disconnect or reorder the existing nodes.
/// When the chain is empty, there are no nodes or links. When there is at
/// least one node, there always are links for the head and the tail of the
/// chain. So, the structure, when not empty, always alternates links and nodes,
/// starting and ending with links.
/// </summary>
/// <remarks>This structure allows to represent different states of a text
/// in time, after operations change it. Each operation introduces a new version
/// (unless you are overwriting the previous version), so that building the
/// text for a version is done by just following the path defined by links
/// among nodes. At any time, you can build the text for any version, while
/// still using a single object to represent all of the versions.
/// Operations usually add new links, and optionally add new nodes; anyway,
/// both nodes and links are immutable items of an unordered set.</remarks>
public class Chain<T>
{
    private readonly Lock _locker = new();
    private int _maxId;

    /// <summary>
    /// Gets or sets the nodes in this chain.
    /// </summary>
    protected List<ChainNode<T>> _nodes = [];

    /// <summary>
    /// Gets or sets the links connecting nodes in this chain.
    /// </summary>
    /// <remarks>These links are indexed by their version tag. Links can be
    /// freely added to or removed from this list, but replacing a link inside
    /// it, or changing the tag of a link already in it, is not supported.
    /// </remarks>
    protected List<ChainLink<T>> _links = [];

    /// <summary>
    /// Gets the nodes in this chain.
    /// </summary>
    public IReadOnlyList<ChainNode<T>> Nodes => _nodes;

    /// <summary>
    /// Gets the links in this chain.
    /// </summary>
    public IReadOnlyList<ChainLink<T>> Links => _links;

    /// <summary>
    /// Gets the per-version global features for this chain. Each entry holds
    /// a snapshot of the accumulated global features at the end of that version.
    /// This is populated in <c>CharChainOperation.UpdateContext</c> after each
    /// operation, and the v0 entry is set by <c>TextController.RunOperations</c>
    /// after calling <see cref="Reset"/>.
    /// </summary>
    public OperationFeatureSet GlobalFeatures { get; } = new();

    #region ID
    /// <summary>
    /// Resets the identifier to the specified seed value. This means that the
    /// next node added to this chain will have an identifier equal to the seed
    /// plus one.
    /// </summary>
    /// <param name="seed">The seed.</param>
    public void ResetId(int seed)
    {
        lock (_locker)
        {
            _maxId = seed;
        }
    }

    /// <summary>
    /// Gets the maximum ordinal among the nodes of all the versions in this
    /// chain.
    /// </summary>
    /// <returns>Max ordinal number.</returns>
    public int GetMaxOrdinal()
    {
        lock (_locker)
        {
            return _nodes.Count == 0 ? 0 : _nodes.Max(n => n.Id);
        }
    }

    /// <summary>
    /// Gets the next available node identifier in this chain.
    /// </summary>
    /// <returns>ID.</returns>
    public int GetNextId()
    {
        lock (_locker)
        {
            return Interlocked.Increment(ref _maxId);
        }
    }

    // ensure that the specified ID will not be assigned to a new node
    private void ReserveId(int id)
    {
        lock (_locker)
        {
            if (id > _maxId) _maxId = id;
        }
    }
    #endregion

    #region Lookup
    // Each version has its own links, so the links are indexed by version tag
    // to avoid scanning those of all the other versions. The index is updated
    // when it is read: the links added since the last time are indexed, and
    // if any was removed without using RemoveLink(s) it is built again. So,
    // code adding links does not have to care about it.
    private readonly Dictionary<string, List<ChainLink<T>>> _linkIndex = [];
    private List<ChainLink<T>>? _indexedList;
    private ChainLink<T>? _lastIndexedLink;
    private int _indexedCount;

    private void ResetLinkIndex()
    {
        _linkIndex.Clear();
        _indexedList = _links;
        _lastIndexedLink = null;
        _indexedCount = 0;
    }

    private void UpdateLinkIndex()
    {
        if (!ReferenceEquals(_indexedList, _links) ||
            _links.Count < _indexedCount ||
            (_indexedCount > 0 &&
             !ReferenceEquals(_links[_indexedCount - 1], _lastIndexedLink)))
        {
            ResetLinkIndex();
        }
        if (_indexedCount == _links.Count) return;

        for (; _indexedCount < _links.Count; _indexedCount++)
        {
            ChainLink<T> link = _links[_indexedCount];
            if (!_linkIndex.TryGetValue(link.Tag,
                out List<ChainLink<T>>? links))
            {
                links = [];
                _linkIndex[link.Tag] = links;
            }
            links.Add(link);
        }
        _lastIndexedLink = _links[^1];
    }

    // get the links of a version, in their order. The list must not be
    // changed by callers; links added later are not in it until the next call
    private List<ChainLink<T>> GetLinks(string tag)
    {
        // the chain can be read by several threads
        lock (_locker)
        {
            UpdateLinkIndex();
            return _linkIndex.GetValueOrDefault(tag) ?? [];
        }
    }

    // get the tags of all the links, in order of appearance
    private List<string> GetLinkTags()
    {
        lock (_locker)
        {
            UpdateLinkIndex();
            return [.. _linkIndex.Keys];
        }
    }

    private void RemoveLink(ChainLink<T> link) => RemoveLinks([link]);

    private void RemoveLinks(IEnumerable<ChainLink<T>> links)
    {
        HashSet<ChainLink<T>> removed = [.. links];
        if (removed.Count == 0) return;

        lock (_locker)
        {
            UpdateLinkIndex();

            // go back to the first link to remove: usually these links are
            // among the last ones, so that there is no need to scan them all
            int start = _links.Count, found = 0;
            while (start > 0 && found < removed.Count)
            {
                if (removed.Contains(_links[--start])) found++;
            }
            if (found == 0) return;

            List<ChainLink<T>> kept = [.. _links.Skip(start)
                .Where(l => !removed.Contains(l))];
            _links.RemoveRange(start, _links.Count - start);
            _links.AddRange(kept);

            bool emptied = false;
            foreach (string tag in removed.Select(l => l.Tag).Distinct())
            {
                if (!_linkIndex.TryGetValue(tag,
                    out List<ChainLink<T>>? tagLinks))
                {
                    continue;
                }
                tagLinks.RemoveAll(removed.Contains);
                emptied |= tagLinks.Count == 0;
            }

            // build the index again if a version has no more links, so that
            // the tags are always in order of appearance
            if (emptied)
            {
                ResetLinkIndex();
            }
            else
            {
                _indexedCount = _links.Count;
                _lastIndexedLink = _links[^1];
            }
        }
    }

    // The lookups by node allow following a whole path by scanning the links
    // of its version only once, rather than once per node. They are built when
    // required and never stored, because the nodes of a link can be changed.

    /// <summary>
    /// Compares pairs of nodes by reference, like the equality operator does.
    /// </summary>
    private sealed class NodePairComparer :
        IEqualityComparer<(ChainNode<T>?, ChainNode<T>?)>
    {
        public static readonly NodePairComparer Instance = new();

        public bool Equals((ChainNode<T>?, ChainNode<T>?) x,
            (ChainNode<T>?, ChainNode<T>?) y) =>
            ReferenceEquals(x.Item1, y.Item1) &&
            ReferenceEquals(x.Item2, y.Item2);

        public int GetHashCode((ChainNode<T>?, ChainNode<T>?) pair) =>
            HashCode.Combine(
                RuntimeHelpers.GetHashCode(pair.Item1),
                RuntimeHelpers.GetHashCode(pair.Item2));
    }

    /// <summary>
    /// Gets the links of the specified version keyed by their source node.
    /// When more links have the same source, the first one is used, just like
    /// in <see cref="GetNextNode"/>. The head link is not included.
    /// </summary>
    private Dictionary<ChainNode<T>, ChainLink<T>> GetLinksBySource(string tag)
    {
        Dictionary<ChainNode<T>, ChainLink<T>> links =
            new(ReferenceEqualityComparer.Instance);
        foreach (ChainLink<T> link in GetLinks(tag))
        {
            if (link.Source != null)
                links.TryAdd(link.Source, link);
        }
        return links;
    }

    /// <summary>
    /// Gets the links of the specified version keyed by their target node.
    /// When more links have the same target, the first one is used, just like
    /// in <see cref="GetPreviousNode"/>. The tail link is not included.
    /// </summary>
    private Dictionary<ChainNode<T>, ChainLink<T>> GetLinksByTarget(string tag)
    {
        Dictionary<ChainNode<T>, ChainLink<T>> links =
            new(ReferenceEqualityComparer.Instance);
        foreach (ChainLink<T> link in GetLinks(tag))
        {
            if (link.Target != null)
                links.TryAdd(link.Target, link);
        }
        return links;
    }

    /// <summary>
    /// Gets the specified count of nodes starting from <paramref name="first"/>
    /// in the specified version.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="first">The first node.</param>
    /// <param name="count">The count of nodes.</param>
    /// <returns>Nodes; they are less than <paramref name="count"/> when the
    /// version ends before.</returns>
    internal List<ChainNode<T>> GetNodeRun(string tag, ChainNode<T> first,
        int count)
    {
        List<ChainNode<T>> nodes = [first];
        if (count < 2) return nodes;

        Dictionary<ChainNode<T>, ChainLink<T>> links = GetLinksBySource(tag);
        while (nodes.Count < count &&
            links.GetValueOrDefault(nodes[^1])?.Target is ChainNode<T> next)
        {
            nodes.Add(next);
        }
        return nodes;
    }
    #endregion

    #region Navigation
    /// <summary>
    /// Gets the node count.
    /// </summary>
    /// <param name="tag">The optional tag filter.</param>
    /// <returns>Count.</returns>
    public int GetNodeCount(string? tag = null)
    {
        if (_nodes.Count == 0) return 0;

        return tag == null
            ? _nodes.Count
            // a version without links is empty or missing
            : Math.Max(0, GetLinks(tag).Count - 1);
    }

    /// <summary>
    /// Gets the link count.
    /// </summary>
    /// <param name="tag">The optional tag filter.</param>
    /// <returns>Count.</returns>
    public int GetLinkCount(string? tag = null)
    {
        return tag == null ? _links.Count : GetLinks(tag).Count;
    }

    private static string GetTagPrefix(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return tag ?? "";
        int i = 0;
        while (i < tag.Length && !char.IsDigit(tag[i])) i++;
        return i == 0 ? "" : tag[..i];
    }

    private static int GetTagNumber(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return int.MinValue;
        int i = 0;
        while (i < tag.Length && !char.IsDigit(tag[i])) i++;
        if (i >= tag.Length) return int.MinValue;

        int j = i;
        while (j < tag.Length && char.IsDigit(tag[j])) j++;

        string numeric = tag[i..j];
        if (int.TryParse(numeric, out int n)) return n;

        return int.MinValue;
    }

    /// <summary>
    /// Gets the a list of unique tags from this chain.
    /// </summary>
    /// <returns>List, sorted alphabetically.</returns>
    public IList<string> GetDistinctTags()
    {
        HashSet<string> tags = [.. _nodes.Select(n => n.SourceTag)
            // exclude empty tags
            .Where(t => t.Length > 0)];

        foreach (string tag in GetLinkTags()) tags.Add(tag);

        // Sort by prefix (alphabetic part) then by the numeric suffix.
        // Example: v1, v2, v10, v11 -> ordered by numeric value 1,2,10,11
        return [.. tags
            .OrderBy(t => GetTagPrefix(t), StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => GetTagNumber(t))];
    }

    /// <summary>
    /// Finds the node with the specified ID.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <returns>Node or null if not found.</returns>
    public ChainNode<T>? FindNode(int id) => _nodes.Find(n => n.Id == id);

    /// <summary>
    /// Finds the node at the specified index in the string resulting from
    /// enumerating all the nodes for version <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="index">The node index.</param>
    /// <returns>Node or null if not found.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    /// <exception cref="ArgumentOutOfRangeException">index</exception>
    public ChainNode<T>? FindNodeByIndex(string tag, int index)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        int i = 0;
        Dictionary<ChainNode<T>, ChainLink<T>> links = GetLinksBySource(tag);
        ChainNode<T>? node = GetFirstNode(tag);
        while (node != null)
        {
            if (i == index) return node;
            i++;
            node = links.GetValueOrDefault(node)?.Target;
        }
        return null;
    }

    /// <summary>
    /// Determines whether <paramref name="node"/> is included in the version
    /// defined by <paramref name="tag"/>.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="tag">The tag.</param>
    /// <returns><c>true</c> if in version; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">node or tag</exception>
    public bool IsNodeInVersion(ChainNode<T> node, string tag)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(tag);

        return GetLinks(tag).Exists(l =>
                             (l.Source == node || l.Target == node));
    }

    /// <summary>
    /// Determines whether <paramref name="node"/> is the first node in the
    /// version defined by <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c> if last node; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">tag or node</exception>
    public bool IsFirstNode(string tag, ChainNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);

        return GetFirstNode(tag) == node;
    }

    /// <summary>
    /// Determines whether <paramref name="node"/> is the last node in the
    /// version defined by <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="node">The node.</param>
    /// <returns><c>true</c> if last node; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">tag or node</exception>
    public bool IsLastNode(string tag, ChainNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);

        return GetLastNode(tag) == node;
    }

    /// <summary>
    /// Gets the first node for the specified version tag.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <returns>Node or null.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public ChainNode<T>? GetFirstNode(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        return _nodes.Count == 0
            ? null
            : (GetLinks(tag).Find(l => l.IsHead)?.Target);
    }

    /// <summary>
    /// Gets the last node for the specified version tag.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <returns>Node or null.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public ChainNode<T>? GetLastNode(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        return _nodes.Count == 0
            ? null
            : (GetLinks(tag).Find(l => l.IsTail)?.Source);
    }

    /// <summary>
    /// Gets the next node from <paramref name="node"/>.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="node">The node.</param>
    /// <returns>Node or null.</returns>
    public ChainNode<T>? GetNextNode(string tag, ChainNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);

        return GetLinks(tag).Find(l => l.Source == node)?.Target;
    }

    /// <summary>
    /// Gets the previous node from <paramref name="node"/>.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="node">The node.</param>
    /// <returns>Node or null.</returns>
    public ChainNode<T>? GetPreviousNode(string tag, ChainNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);

        return GetLinks(tag).Find(l => l.Target == node)?.Source;
    }

    /// <summary>
    /// Determines whether <paramref name="node"/> is at any distance before
    /// <paramref name="refNode"/> in the version defined by
    /// <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The versopm tag.</param>
    /// <param name="node">The node.</param>
    /// <param name="refNode">The reference node.</param>
    /// <returns><c>true</c> if before; otherwise, <c>false</c>.</returns>
    public bool IsNodeBefore(string tag, ChainNode<T> node, ChainNode<T> refNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(refNode);

        if (node == refNode) return true;

        Dictionary<ChainNode<T>, ChainLink<T>> links = GetLinksBySource(tag);
        ChainNode<T>? n = node;
        while (n != null)
        {
            if (n == refNode) return true;
            n = links.GetValueOrDefault(n)?.Target;
        }
        return false;
    }

    /// <summary>
    /// Determines whether <paramref name="node"/> is at any distance after
    /// <paramref name="refNode"/> in the version defined by
    /// <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="node">The node.</param>
    /// <param name="refNode">The other node.</param>
    /// <param name="min">The minimum distance required between node and
    /// reference node, or -1 to just check if reference node comes after node.
    /// </param>
    /// <param name="max">The maximum distance allowed between node and
    /// reference node, or -1 to just check if reference node comes after node.
    /// </param>
    /// <returns><c>true</c> if after; otherwise, <c>false</c>.</returns>
    public bool IsNodeAfter(string tag, ChainNode<T> node, ChainNode<T> refNode,
        int min = -1, int max = -1)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(refNode);

        Dictionary<ChainNode<T>, ChainLink<T>> links = GetLinksByTarget(tag);
        ChainNode<T>? n = node;
        for (int distance = 0; n != null; distance++)
        {
            if (n == refNode)
            {
                if (min > -1 && distance < min) return false;
                if (max > -1 && distance > max) return false;
                return true;
            }
            n = links.GetValueOrDefault(n)?.Source;
        }
        return false;
    }

    /// <summary>
    /// Gets the link preceding the specified node.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="node">The reference node or null.</param>
    /// <returns>Link or null if not found or input node was null.</returns>
    /// <exception cref="ArgumentNullException">tag or node</exception>
    public ChainLink<T>? GetNodePreviousLink(string tag, ChainNode<T>? node)
    {
        if (node == null || !HasVersion(tag)) return null;

        return GetLinks(tag).Find(l => l.Target == node);
    }

    /// <summary>
    /// Gets the link following the specified node.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="node">The reference node or null.</param>
    /// <returns>Link or null if not found or input node was null.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public ChainLink<T>? GetNodeNextLink(string tag, ChainNode<T>? node)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (node == null || !HasVersion(tag)) return null;

        return GetLinks(tag).Find(l => l.Source == node);
    }

    /// <summary>
    /// Gets the link preceding the specified link.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="link">The reference link or null.</param>
    /// <returns>Link or null if not found or input node was null.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public ChainLink<T>? GetPreviousLink(string tag, ChainLink<T>? link)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (link?.IsHead != false || !HasVersion(tag)) return null;

        return GetLinks(tag).Find(l => l.Target == link.Source);
    }

    /// <summary>
    /// Gets the link following the specified link.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="link">The reference link.</param>
    /// <returns>Link or null if not found or input node was null.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public ChainLink<T>? GetNextLink(string tag, ChainLink<T>? link)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (link?.IsTail != false || !HasVersion(tag)) return null;

        return GetLinks(tag).Find(l => l.Source == link.Target);
    }

    /// <summary>
    /// Gets the nodes for the specified version tag, in their order.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="source">True to collect only those nodes having their
    /// source tag equal to <paramref name="tag"/>.</param>
    /// <returns>The nodes.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public IList<ChainNode<T>> GetTagNodes(string tag, bool source = false)
    {
        ArgumentNullException.ThrowIfNull(tag);

        // none if empty
        if (_nodes.Count == 0) return [];

        // get the first node for tag
        ChainNode<T>? first = GetFirstNode(tag);
        if (first == null) return [];

        // get the next nodes in order
        List<ChainNode<T>> nodes = first.SourceTag == tag || !source
            ? [first] : [];
        Dictionary<ChainNode<T>, ChainLink<T>> links = GetLinksBySource(tag);
        ChainNode<T>? n = links.GetValueOrDefault(first)?.Target;
        int count = 1;
        while (n != null)
        {
            // a path cannot have more nodes than those in the chain
            if (++count > _nodes.Count)
            {
                throw new InvalidOperationException(
                    $"Circular path in version {tag}");
            }
            if (n.SourceTag == tag || !source) nodes.Add(n);
            n = links.GetValueOrDefault(n)?.Target;
        }
        return nodes;
    }

    /// <summary>
    /// Enumerates the nodes for the specified version tag, in their order.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <returns>The nodes.</returns>
    /// <exception cref="ArgumentNullException">tag</exception>
    public IEnumerable<ChainNode<T>> EnumerateTagNodes(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        return InnerEnumerate();

        IEnumerable<ChainNode<T>> InnerEnumerate()
        {
            // none if empty
            if (_nodes.Count == 0) yield break;

            // get the first node for tag
            ChainNode<T>? first = GetFirstNode(tag);
            if (first == null) yield break;
            yield return first;

            // get the next nodes in order
            ChainNode<T>? n = GetNextNode(tag, first);
            while (n != null)
            {
                yield return n;
                n = GetNextNode(tag, n);
            }
        }
    }
    #endregion

    #region Delete
    /// <summary>
    /// Deletes the specified node unless it's not connected.
    /// </summary>
    /// <remarks>Deleting a node implies adding new links which short-circuit
    /// the connection between its left and right nodes. If current and new
    /// tags are equal, the old links will be removed.</remarks>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="node">The node to delete.</param>
    /// <returns>True if deleted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, node</exception>
    public bool Delete(string tag, string newTag, ChainNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(node);

        // delete Z:
        // [A] A:Z [Z] Z:B [B]
        // =>
        // [A] A:B* [B] (old: A:Z, Z:B)

        // the left link is A:Z (target=Z) and the right link is Z:B (source=Z)
        ChainLink<T>? left = GetNodePreviousLink(tag, node);
        ChainLink<T>? right = GetNodeNextLink(tag, node);

        if (left == null || right == null) return false;

        // the only node: -:A [A] A:-
        if (left.IsHead && right.IsTail)
        {
            // an empty version has no links
            if (tag == newTag) RemoveVersion(tag);
            return true;
        }

        // first node: (-:A [A] A:B) [B] B:-
        if (left.IsHead)
        {
            // copy the source state into a new one excluding left+right links
            AddVersion(tag, newTag, left, right);

            // add new head link
            _links.Add(new ChainLink<T>(newTag, null, right.Target));

            // if new tag is the same as tag, delete the old head link
            if (tag == newTag)
            {
                RemoveLink(left);
                RemoveLink(right);
            }

            return true;
        }

        // last node: -:A [A] (A:B [B] B:-)
        if (right.IsTail)
        {
            // copy the source state into a new one excluding left+right links
            AddVersion(tag, newTag, left, right);

            // add new tail link
            _links.Add(new ChainLink<T>(newTag, left.Source, null));

            // if new tag is the same as tag, delete the old links
            if (tag == newTag)
            {
                RemoveLink(right);
                RemoveLink(left);
            }

            return true;
        }

        // inner node: -:A [A] (A:Z [Z] Z:B) [B] B:-
        // copy the source state into a new one excluding left+right links
        AddVersion(tag, newTag, left, right);

        // add new link A:B
        _links.Add(new ChainLink<T>(newTag, left.Source, right.Target));

        // if newTag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLink(left);
            RemoveLink(right);
        }

        return true;
    }

    private List<ChainLink<T>> GetLinksBetween(string tag, ChainNode<T> start,
        ChainNode<T> end)
    {
        if (start == end) return [];

        Dictionary<ChainNode<T>, ChainLink<T>> nextLinks =
            GetLinksBySource(tag);
        List<ChainLink<T>> links = [];
        ChainNode<T>? n = start;
        while (n != null)
        {
            if (!nextLinks.TryGetValue(n, out ChainLink<T>? link)) break;
            links.Add(link);
            if (link.Target == end) break;

            n = link.Target;
        }
        return links;
    }

    // get the nodes from first to last, or null if last does not follow first
    private List<ChainNode<T>>? GetRange(string tag, ChainNode<T> first,
        ChainNode<T> last)
    {
        List<ChainNode<T>> nodes = [first];
        foreach (ChainLink<T> link in GetLinksBetween(tag, first, last))
        {
            if (link.Target != null) nodes.Add(link.Target);
        }
        return nodes[^1] == last ? nodes : null;
    }

    private ChainLink<T>? GetTailLink(string tag)
    {
        return GetLinks(tag).Find(l => l.IsTail);
    }

    /// <summary>
    /// Deletes the specified range of nodes unless the reference nodes are
    /// not connected.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="firstNode">The first node to delete.</param>
    /// <param name="lastNode">The last node to delete.</param>
    /// <returns>True if deleted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, firstNode, lastNode
    /// </exception>
    public bool DeleteRange(string tag, string newTag, ChainNode<T> firstNode,
        ChainNode<T> lastNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(firstNode);
        ArgumentNullException.ThrowIfNull(lastNode);

        // any node in a version has a link at its left and another at its
        // right: when it is at an edge, this is a head or tail link
        ChainLink<T>? left = GetNodePreviousLink(tag, firstNode);
        ChainLink<T>? right = GetNodeNextLink(tag, lastNode);
        if (left == null || right == null) return false;

        // get the inner links; nope if last does not follow first
        List<ChainLink<T>> links = GetLinksBetween(tag, firstNode, lastNode);
        if (firstNode != lastNode &&
            (links.Count == 0 || links[^1].Target != lastNode))
        {
            return false;
        }

        // if deleting all nodes, just remove all the links from the version,
        // or do not copy any link to the new version
        if (left.IsHead && right.IsTail)
        {
            if (tag == newTag) RemoveVersion(tag);
            return true;
        }

        // -:A [A] (A:B [B] B:C [C] C:D) [D] D:-
        // =>
        // -:A [A] A:D* [D] D:- (old: A:B, B:C, C:D)
        // A is missing when deleting from the first node, and D is missing
        // when deleting up to the last one: so, A:D* is a head or tail link
        links.Add(left);
        links.Add(right);

        // copy the source state into a new one excluding left+right+inner links
        AddVersion(tag, newTag, [.. links]);

        // add the new link
        _links.Add(new ChainLink<T>(newTag, left.Source, right.Target));

        // if new tag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLinks(links);
        }

        return true;
    }
    #endregion

    #region Insert
    /// <summary>
    /// Supplies the identifier and the source tag to the specified node
    /// where not present.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="sourceTag">The source tag.</param>
    /// <exception cref="ArgumentNullException">node or sourceTag</exception>
    protected void SupplyNodeMetadata(ChainNode<T> node, string sourceTag)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(sourceTag);

        if (node.Id == 0) node.Id = GetNextId();
        else ReserveId(node.Id);
        if (node.SourceTag.Length == 0) node.SourceTag = sourceTag;
    }

    /// <summary>
    /// Supply the identifiers and the source tag to the specified nodes
    /// where not present.
    /// </summary>
    /// <param name="nodes">The nodes.</param>
    /// <param name="sourceTag">The source tag.</param>
    /// <exception cref="ArgumentNullException">node or sourceTag</exception>
    protected void SupplyNodeMetadata(IList<ChainNode<T>> nodes, string sourceTag)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(sourceTag);

        // the IDs already set must not be assigned to other nodes
        foreach (ChainNode<T> node in nodes) ReserveId(node.Id);

        foreach (ChainNode<T> node in nodes.Where(n => n.Id == 0))
        {
            node.Id = GetNextId();
            if (node.SourceTag.Length == 0) node.SourceTag = sourceTag;
        }
    }

    /// <summary>
    /// Adds the specified node to the nodes of this chain, unless already
    /// present (as happens when moving a node).
    /// </summary>
    /// <param name="node">The node.</param>
    private void AddNode(ChainNode<T> node)
    {
        if (!_nodes.Contains(node)) _nodes.Add(node);
    }

    /// <summary>
    /// Inserts <paramref name="newNode"/> before <paramref name="refNode"/>,
    /// unless the reference node is not connected.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="refNode">The reference node.</param>
    /// <param name="newNode">The new node.</param>
    /// <returns>True if inserted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, refNode, newNodes
    /// </exception>
    public bool InsertBefore(string tag, string newTag, ChainNode<T> refNode,
        ChainNode<T> newNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(refNode);
        ArgumentNullException.ThrowIfNull(newNode);

        // get the link connecting the reference node to the previous node
        ChainLink<T>? link = GetNodePreviousLink(tag, refNode);

        // nope if node is not connected to any other node
        if (link == null) return false;

        // supply ID to newNode if it does not have one
        SupplyNodeMetadata(newNode, newTag);
        // add the new node
        AddNode(newNode);

        // insert [X] before head:
        // -:A [A] A:B ([B]) B:-
        // =>
        // (-:X [X] X:A) [A] A:B [B] B:-
        if (link.IsHead)
        {
            // copy the source state into a new one excluding the head link
            AddVersion(tag, newTag, link);

            // [X] X:A* [A]
            _links.Add(new ChainLink<T>(newTag, null, newNode));

            // [A] A:B* [B]
            _links.Add(new ChainLink<T>(newTag, newNode, refNode));

            // if newTag is the same as tag, delete the old link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // insert [X] before tail:
        // -:A [A] A:B ([B]) B:-
        // =>
        // -:A [A] (A:X [X] X:B) [B] B:- (old: A:B)
        if (IsLastNode(tag, link.Target!))
        {
            // copy the source state into a new one excluding the tail link
            AddVersion(tag, newTag, link);

            // [A] A:X* [X]
            _links.Add(new ChainLink<T>(newTag, link.Source, newNode));

            // [X] X:B* [B]
            _links.Add(new ChainLink<T>(newTag, newNode, refNode));

            // if newTag is the same as tag, delete the old link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // inner insert:
        // -:A [A] A:B ([B]) B:C [C] C:-
        // =>
        // -:A [A] (A:X [X] X:B) [B] B:C [C] C:- (old: A:B)
        // copy the source state into a new one excluding the link to be removed
        AddVersion(tag, newTag, link);

        // [A] A:X [X]
        _links.Add(new ChainLink<T>(newTag, link.Source, newNode));

        // [X] X:B [B]
        _links.Add(new ChainLink<T>(newTag, newNode, refNode));

        // if newTag is the same as tag, delete the old link
        if (tag == newTag) RemoveLink(link);

        return true;
    }

    /// <summary>
    /// Inserts <paramref name="newNode"/> after <paramref name="refNode"/>,
    /// unless the reference node is not connected.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="newTag">The new tag.</param>
    /// <param name="refNode">The reference node.</param>
    /// <param name="newNode">The new node.</param>
    /// <returns>True if inserted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, refNode, newNodes
    /// </exception>
    public bool InsertAfter(string tag, string newTag, ChainNode<T> refNode,
        ChainNode<T> newNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(refNode);
        ArgumentNullException.ThrowIfNull(newNode);

        // get the link connecting the reference node to the next node
        ChainLink<T>? link = GetNodeNextLink(tag, refNode);

        // nope if node is not connected to any other node
        if (link == null) return false;

        // insert [X] after tail = append (which adds the node)
        // -:A [A] A:B ([B]) B:-
        if (link.IsTail)
        {
            Append(tag, newTag, newNode);
            return true;
        }

        // supply ID to newNode if it does not have one
        SupplyNodeMetadata(newNode, newTag);
        // add the new node
        AddNode(newNode);

        // insert [X] after head:
        // -:A ([A]) A:B [B] B:-
        // =>
        // -:A [A] A:X [X] X:B [B] B:- (old: A:B)
        if (IsFirstNode(tag, link.Source!))
        {
            // copy the source state into a new one excluding the head link
            AddVersion(tag, newTag, link);

            // [A] A:X* [X]
            _links.Add(new ChainLink<T>(newTag, refNode, newNode));

            // [X] X:B* [B]
            _links.Add(new ChainLink<T>(newTag, newNode, link.Target));

            // if newTag is the same as tag, delete the old link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // inner insert:
        // -:A [A] A:B ([B]) B:C [C] C:-
        // =>
        // -:A [A] A:B [B] (B:X [X] X:C) [C] C:- (old: B:C)
        // copy the source state into a new one excluding the link to be removed
        AddVersion(tag, newTag, link);

        // [B] B:X* [X]
        _links.Add(new ChainLink<T>(newTag, refNode, newNode));

        // [X] X:C* [C]
        _links.Add(new ChainLink<T>(newTag, newNode, link.Target));

        // if newTag is the same as tag, delete the old link
        if (tag == newTag) RemoveLink(link);

        return true;
    }

    /// <summary>
    /// Inserts the specified range of nodes before <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="refNode">The reference node.</param>
    /// <param name="newNodes">The new nodes.</param>
    /// <returns>True if inserted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, refNode, newNodes
    /// </exception>
    public bool InsertRangeBefore(string tag, string newTag, ChainNode<T> refNode,
        IList<ChainNode<T>> newNodes)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(refNode);
        ArgumentNullException.ThrowIfNull(newNodes);

        // insert [B] B:C [C] before [D]:
        // [A] A:D ([D]) D:E [E]
        // =>
        // [A] (A:B* [B]* B:C* [C]* C:D*) [D] D:E [E] (old: A:D)

        // get the link connecting the reference node to the previous node
        ChainLink<T>? link = GetNodePreviousLink(tag, refNode);
        if (link == null) return false;

        // if nothing to insert, just copy the version
        if (newNodes.Count == 0)
        {
            AddVersion(tag, newTag);
            return true;
        }

        // supply IDs to newNodes if they do not have one
        SupplyNodeMetadata(newNodes, newTag);
        // add nodes
        _nodes.AddRange(newNodes);
        // add links between new nodes
        _links.AddRange(BuildLinksFrom(newTag, newNodes));

        // insert [X] X:Y [Y] before head:
        // -:A [A] A:B ([B]) B:-
        // =>
        // (-:X [X] X:Y [Y] Y:A) [A] A:B [B] B:-
        if (link.IsHead)
        {
            // copy the source state into a new one excluding the head link
            AddVersion(tag, newTag, link);

            // (-:X [X] X:Y [Y] Y:A) [A]
            _links.Add(new ChainLink<T>(newTag, null, newNodes[0]));

            // [A] A:B [B] B:-
            _links.Add(new ChainLink<T>(newTag, newNodes[^1], refNode));

            // if newTag is the same as tag, delete the old head link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // insert [X] X:Y [Y] before tail:
        // -:A [A] A:B ([B]) B:-
        // =>
        // -:A [A] (A:X [X] X:Y [Y] Y:B) [B] B:- (old: A:B)
        if (IsLastNode(tag, link.Target!))
        {
            // copy the source state into a new one excluding the tail link
            AddVersion(tag, newTag, link);

            // [A] A:X [X]
            _links.Add(new ChainLink<T>(newTag, link.Source, newNodes[0]));

            // [X] X:Y [Y]
            _links.Add(new ChainLink<T>(newTag, newNodes[^1], refNode));

            // if newTag is the same as tag, delete the old tail link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // inner insert:
        // -:A [A] A:B ([B]) B:C [C] C:-
        // =>
        // -:A [A] (A:X [X] X:Y [Y] Y:B) [B] B:C [C] C:- (old: A:B)
        // copy the source state into a new one excluding the link to be removed
        AddVersion(tag, newTag, link);

        // [A] A:X* [X]
        _links.Add(new ChainLink<T>(newTag, link.Source, newNodes[0]));

        // [Y] Y:B* [B]
        _links.Add(new ChainLink<T>(newTag, newNodes[^1], refNode));

        // if newTag is the same as tag, delete the old link
        if (tag == newTag) RemoveLink(link);

        return true;
    }

    /// <summary>
    /// Inserts the specified range of nodes after <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="refNode">The reference node.</param>
    /// <param name="newNodes">The new nodes.</param>
    /// <returns>True if inserted.</returns>
    /// <exception cref="ArgumentNullException">tag, newTag, refNode, newNodes
    /// </exception>
    public bool InsertRangeAfter(string tag, string newTag, ChainNode<T> refNode,
        IList<ChainNode<T>> newNodes)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(refNode);
        ArgumentNullException.ThrowIfNull(newNodes);

        // insert [B] B:C [C] after [A]:
        // ([A]) A:D [D] D:E [E]
        // =>
        // [A] (A:B* [B]* B:C* [C]* C:D*) [D] D:E [E] (old: A:D)

        // get the link connecting the reference node to the next node
        ChainLink<T>? link = GetNodeNextLink(tag, refNode);
        if (link == null) return false;

        // if nothing to insert, just copy the version
        if (newNodes.Count == 0)
        {
            AddVersion(tag, newTag);
            return true;
        }

        // insert [X] X:Y [Y] after tail = append (which adds the nodes and
        // the links between them: adding them here too would duplicate them)
        if (link.IsTail)
        {
            AppendRange(tag, newTag, newNodes);
            return true;
        }

        // supply IDs to newNodes if they do not have one
        SupplyNodeMetadata(newNodes, newTag);
        // add nodes
        _nodes.AddRange(newNodes);
        // add links between new nodes
        _links.AddRange(BuildLinksFrom(newTag, newNodes));

        // insert [X] X:Y [Y] after head:
        // -:A ([A]) A:B [B] B:-
        // =>
        // -:A [A] A:X [X] X:Y [Y] Y:B [B] B:- (old: A:B)
        if (IsFirstNode(tag, link.Source!))
        {
            // copy the source state into a new one excluding the head link
            AddVersion(tag, newTag, link);

            // -:A [A] A:X [X]
            _links.Add(new ChainLink<T>(newTag, refNode, newNodes[0]));

            // [X] X:Y [Y]
            _links.Add(new ChainLink<T>(newTag, newNodes[^1], link.Target));

            // if newTag is the same as tag, delete the old link
            if (tag == newTag) RemoveLink(link);

            return true;
        }

        // inner insert:
        // -:A [A] A:B ([B]) B:C [C] C:-
        // =>
        // -:A [A] A:B [B] (B:X [X] X:Y [Y] Y:C) [C] C:- (old: B:C)
        // copy the source state into a new one excluding the link to be removed
        AddVersion(tag, newTag, link);

        // [B] B:X* [X]
        _links.Add(new ChainLink<T>(newTag, refNode, newNodes[0]));

        // [Y] Y:C* [C]
        _links.Add(new ChainLink<T>(newTag, newNodes[^1], link.Target));

        // if newTag is the same as tag, delete the old link
        if (tag == newTag) RemoveLink(link);

        return true;
    }
    #endregion

    #region Append
    /// <summary>
    /// Appends <paramref name="newNode"/> at the end of this chain.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="newNode">The new node.</param>
    /// <exception cref="ArgumentNullException">tag, newTag, newNode</exception>
    public void Append(string tag, string newTag, ChainNode<T> newNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(newNode);

        // supply ID to newNode if it does not have one
        SupplyNodeMetadata(newNode, newTag);

        // copy the source state into a new one except for tail link
        ChainLink<T>? oldTail = GetTailLink(tag);
        AddVersion(tag, newTag, oldTail);

        // append D:
        // [A] A:B [B] B:C [C]
        // =>
        // [A] A:B [B] B:C [C] C:D* [D]

        // append after last node; if there is none, the version is empty
        // and this is its head link
        _links.Add(new ChainLink<T>(newTag, oldTail?.Source, newNode));

        // if newTag is the same as tag, remove the old tail link
        if (tag == newTag && oldTail != null) RemoveLink(oldTail);

        // add new tail link
        _links.Add(new ChainLink<T>(newTag, newNode, null));

        // add the new node
        AddNode(newNode);
    }

    /// <summary>
    /// Appends <paramref name="nodes"/> at the end of this chain.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="nodes">The new nodes.</param>
    public void AppendRange(string tag, string newTag, IList<ChainNode<T>> nodes)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(nodes);

        // if nothing to add, just return
        if (nodes.Count == 0) return;

        // supply IDs to newNodes if they do not have one
        SupplyNodeMetadata(nodes, newTag);

        // add links between new nodes
        _links.AddRange(BuildLinksFrom(newTag, nodes));

        // copy the source state into a new one except for tail link
        ChainLink<T>? oldTail = GetTailLink(tag);
        AddVersion(tag, newTag, oldTail);

        // append after last node; if there is none, the version is empty
        // and this is its head link
        _links.Add(new ChainLink<T>(newTag, oldTail?.Source, nodes[0]));

        // add new tail link
        _links.Add(new ChainLink<T>(newTag, nodes[^1], null));

        // if newTag is the same as tag, remove the old tail link
        if (tag == newTag && oldTail != null) RemoveLink(oldTail);

        _nodes.AddRange(nodes);
    }

    /// <summary>
    /// Reset this chain setting the specified nodes as its base.
    /// </summary>
    /// <remarks>When setting the base text nodes, use this method rather than
    /// <see cref="AppendRange(string, string, IList{ChainNode{T}})"/>, because
    /// this updates the inner ID seed.</remarks>
    /// <param name="nodes">The nodes.</param>
    public void Reset(IList<ChainNode<T>> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        Clear();

        AppendRange("", "v0", nodes);
        lock (_locker)
        {
            _maxId = nodes.Count == 0 ? 0 : nodes.Max(n => n.Id);
        }
    }
    #endregion

    #region Replace
    /// <summary>
    /// Replaces the specified node with a new one.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="oldNode">The old node.</param>
    /// <param name="newNode">The new node.</param>
    /// <returns>True if replaced.</returns>
    public bool Replace(string tag, string newTag, ChainNode<T> oldNode,
        ChainNode<T> newNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(oldNode);
        ArgumentNullException.ThrowIfNull(newNode);

        if (!InsertBefore(tag, newTag, oldNode, newNode)) return false;
        return Delete(newTag, newTag, oldNode);
    }

    /// <summary>
    /// Replaces the range defined by <paramref name="firstNode"/> and
    /// <paramref name="lastNode"/> with <paramref name="newNodes"/>.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="firstNode">The first node.</param>
    /// <param name="lastNode">The last node.</param>
    /// <param name="newNodes">The new nodes.</param>
    /// <returns>True if replaced.</returns>
    public bool ReplaceRange(string tag, string newTag, ChainNode<T> firstNode,
        ChainNode<T> lastNode, IList<ChainNode<T>> newNodes)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(firstNode);
        ArgumentNullException.ThrowIfNull(lastNode);
        ArgumentNullException.ThrowIfNull(newNodes);

        // replacing with nothing is deleting
        if (newNodes.Count == 0)
            return DeleteRange(tag, newTag, firstNode, lastNode);

        if (!InsertRangeBefore(tag, newTag, firstNode, newNodes)) return false;
        return DeleteRange(newTag, newTag, firstNode, lastNode);
    }
    #endregion

    #region Move    
    /// <summary>
    /// Moves <paramref name="node"/> to the position before
    /// <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="newTag">The new tag.</param>
    /// <param name="node">The chain node.</param>
    /// <param name="refNode">The reference node.</param>
    /// <returns>True if moved.</returns>
    public bool MoveBefore(string tag, string newTag, ChainNode<T> node,
        ChainNode<T> refNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(refNode);

        // nope if node is the same as refNode
        if (node == refNode) return false;

        // if node is immediately before refNode, it is already in place:
        // nothing to do but copy the version (inserting it before refNode
        // would link it to itself)
        if (GetNextNode(tag, node) == refNode)
        {
            AddVersion(tag, newTag);
            return true;
        }

        // else insert before node refNode and delete node
        if (!InsertBefore(tag, newTag, refNode, node)) return false;
        return Delete(newTag, newTag, node);
    }

    /// <summary>
    /// Moves <paramref name="node"/> to the position after
    /// <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="newTag">The new tag.</param>
    /// <param name="node">The chain node.</param>
    /// <param name="refNode">The reference node.</param>
    /// <returns>True if moved.</returns>
    public bool MoveAfter(string tag, string newTag, ChainNode<T> node,
        ChainNode<T> refNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(refNode);

        if (node == refNode) return false;

        // if node is immediately after refNode, it is already in place:
        // nothing to do but copy the version (inserting it after refNode
        // would link it to itself, and deleting it would drop it)
        if (GetNextNode(tag, refNode) == node)
        {
            AddVersion(tag, newTag);
            return true;
        }

        if (!InsertAfter(tag, newTag, refNode, node)) return false;
        return Delete(newTag, newTag, node);
    }

    /// <summary>
    /// Moves the range defined by <paramref name="firstNode"/> and
    /// <paramref name="lastNode"/> before <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="firstNode">The first node.</param>
    /// <param name="lastNode">The last node.</param>
    /// <param name="refNode">The reference node.</param>
    /// <returns>True if moved.</returns>
    public bool MoveRangeBefore(string tag, string newTag, ChainNode<T> firstNode,
        ChainNode<T> lastNode, ChainNode<T> refNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(firstNode);
        ArgumentNullException.ThrowIfNull(lastNode);
        ArgumentNullException.ThrowIfNull(refNode);

        // nope if firstNode or lastNode or ref node are the same
        if (firstNode == refNode || lastNode == refNode) return false;

        // if firstNode is after lastNode, swap them
        if (IsNodeAfter(tag, firstNode, lastNode))
        {
            (firstNode, lastNode) = (lastNode, firstNode);
        }

        // nope if not a range, or if ref node is inside it
        if (GetRange(tag, firstNode, lastNode)?.Contains(refNode) != false)
            return false;

        // get links before firstNode and after lastNode
        ChainLink<T>? left = GetNodePreviousLink(tag, firstNode);
        ChainLink<T>? right = GetNodeNextLink(tag, lastNode);
        ChainLink<T>? refLeft = GetNodePreviousLink(tag, refNode);

        // nope if firstNode or lastNode or ref node are not connected
        if (left == null || right == null || refLeft == null) return false;

        // if lastNode is immediately before refNode, the range is already
        // positioned right before it: nothing to do but copy the version
        if (refLeft == right)
        {
            AddVersion(tag, newTag);
            return true;
        }

        // copy the source state into a new one except for left+right links
        AddVersion(tag, newTag, left, right, refLeft);

        // move head range AB before D:
        // (-:A [A] A:B [B]) B:C [C] C:D [D] D:E [E] E:-
        // =>
        // (-:C [C] C:A [A] A:B [B]) B:D [D] D:E [E] E:-
        if (left.IsHead)
        {
            // add -:C
            _links.Add(new ChainLink<T>(newTag, null, right.Target));
            // add C:A
            _links.Add(new ChainLink<T>(newTag, refLeft.Source, firstNode));
            // add B:D
            _links.Add(new ChainLink<T>(newTag, lastNode, refNode));
        }
        // move tail range DE before B:
        // -:A [A] A:B [B] B:C [C] (C:D [D] D:E [E] E:-)
        // =>
        // -:A [A] A:D [D] D:E [E] E:B [B] B:C [C] C:-
        else if (right.IsTail)
        {
            // add A:D
            _links.Add(new ChainLink<T>(newTag, refLeft.Source, firstNode));
            // add E:B
            _links.Add(new ChainLink<T>(newTag, lastNode, refNode));
            // add C:-
            _links.Add(new ChainLink<T>(newTag, left.Source, null));
        }
        // move inner range DE before B:
        // -:A [A] A:B [B] B:C [C] (C:D [D] D:E [E] E:F) [F] F:-
        // =>
        // -:A [A] A:D [D] D:E [E] E:B [B] B:C [C] C:F [F] F:-
        else
        {
            // add A:D
            _links.Add(new ChainLink<T>(newTag, refLeft.Source, firstNode));
            // add E:B
            _links.Add(new ChainLink<T>(newTag, lastNode, refNode));
            // add C:F
            _links.Add(new ChainLink<T>(newTag, left.Source, right.Target));
        }

        // if newTag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLink(left);
            RemoveLink(right);
            RemoveLink(refLeft);
        }

        return true;
    }

    /// <summary>
    /// Moves the range defined by <paramref name="firstNode"/> and
    /// <paramref name="lastNode"/> after <paramref name="refNode"/>.
    /// </summary>
    /// <param name="tag">The current version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="firstNode">The first node.</param>
    /// <param name="lastNode">The last node.</param>
    /// <param name="refNode">The reference node.</param>
    /// <returns>True if moved.</returns>
    public bool MoveRangeAfter(string tag, string newTag, ChainNode<T> firstNode,
        ChainNode<T> lastNode, ChainNode<T> refNode)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(firstNode);
        ArgumentNullException.ThrowIfNull(lastNode);
        ArgumentNullException.ThrowIfNull(refNode);

        // nope if firstNode or lastNode or ref node are the same
        if (firstNode == refNode || lastNode == refNode) return false;

        // if firstNode is after lastNode, swap them
        if (IsNodeAfter(tag, firstNode, lastNode))
        {
            (firstNode, lastNode) = (lastNode, firstNode);
        }

        // nope if not a range, or if ref node is inside it
        if (GetRange(tag, firstNode, lastNode)?.Contains(refNode) != false)
            return false;

        // get links before firstNode and after lastNode
        ChainLink<T>? left = GetNodePreviousLink(tag, firstNode);
        ChainLink<T>? right = GetNodeNextLink(tag, lastNode);
        ChainLink<T>? refRight = GetNodeNextLink(tag, refNode);

        // nope if firstNode or lastNode or ref node are not connected
        if (left == null || right == null || refRight == null) return false;

        // if firstNode is immediately after refNode, the range is already
        // positioned right after it: nothing to do but copy the version
        if (refRight == left)
        {
            AddVersion(tag, newTag);
            return true;
        }

        // copy the source state into a new one except for left+right links
        AddVersion(tag, newTag, left, right, refRight);

        // move head range AB after D:
        // (-:A [A] A:B [B] B:C) [C] C:D [D]^ D:E [E] E:-
        // =>
        // (-:C) [C] (C:D [D] (D:A [A] A:B [B] B:E) [E] E:-
        if (left.IsHead)
        {
            // add -:C
            _links.Add(new ChainLink<T>(newTag, null, right.Target));
            // add C:D
            _links.Add(new ChainLink<T>(newTag, refNode, firstNode));
            // add B:E
            _links.Add(new ChainLink<T>(newTag, lastNode, refRight.Target));
        }
        // move tail range DE after B:
        // -:A [A] A:B [B]^ B:C [C] (C:D [D] D:E [E] E:-)
        // =>
        // -:A [A] A:B [B] (B:D [D] D:E [E] E:C) [C] (C:-)
        else if (right.IsTail)
        {
            // add B:D
            _links.Add(new ChainLink<T>(newTag, refNode, firstNode));
            // add E:C
            _links.Add(new ChainLink<T>(newTag, lastNode, refRight.Target));
            // add C:-
            _links.Add(new ChainLink<T>(newTag, left.Source, null));
        }
        // move inner range DE after B:
        // -:A [A] A:B [B]^ B:G [G] ... C:D [D] D:E [E] F:- (old: B:G, C:D, E:F)
        // =>
        // -:A [A] A:B [B] (B:D [D] D:E [E] E:G) [G] ... C:F [F] F:-
        else
        {
            // add B:D
            _links.Add(new ChainLink<T>(newTag, refNode, firstNode));
            // add E:G
            _links.Add(new ChainLink<T>(newTag, lastNode, refRight.Target));
            // add C:F
            _links.Add(new ChainLink<T>(newTag, left.Source, right.Target));
        }

        // if newTag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLink(left);
            RemoveLink(right);
            RemoveLink(refRight);
        }

        return true;
    }
    #endregion

    #region Swap    
    /// <summary>
    /// Swaps node <paramref name="node1"/> with <paramref name="node2"/>.
    /// </summary>
    /// <param name="tag">The tag.</param>
    /// <param name="newTag">The new tag.</param>
    /// <param name="node1">The node 1.</param>
    /// <param name="node2">The node 2.</param>
    /// <returns>True if swapped.</returns>
    public bool Swap(string tag, string newTag, ChainNode<T> node1,
        ChainNode<T> node2)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(node1);
        ArgumentNullException.ThrowIfNull(node2);

        // nope if node1 is the same as node2
        if (node1 == node2) return false;

        // if node1 is after node2, swap them
        if (IsNodeAfter(tag, node1, node2))
        {
            (node1, node2) = (node2, node1);
        }

        // get links around node1 and node2
        ChainLink<T>? left1 = GetNodePreviousLink(tag, node1);
        ChainLink<T>? right1 = GetNodeNextLink(tag, node1);
        ChainLink<T>? left2 = GetNodePreviousLink(tag, node2);
        ChainLink<T>? right2 = GetNodeNextLink(tag, node2);

        // nope if node1 or node2 are not connected
        if (left1 == null || right1 == null || left2 == null || right2 == null)
            return false;

        // copy the source state into a new one except for left+right links
        AddVersion(tag, newTag, left1, right1, left2, right2);

        // adjacent: swap B with C:
        // -:A [A] (A:B [B] (B:C) [C] C:D) [D] D:E [E] E:-
        // =>
        // -:A [A] (A:C [C] C:B [B] B:D) [D] D:E [E] E:-
        if (right1 == left2)
        {
            // add A:C
            _links.Add(new ChainLink<T>(newTag, left1.Source, node2));
            // add C:B
            _links.Add(new ChainLink<T>(newTag, node2, node1));
            // add B:D
            _links.Add(new ChainLink<T>(newTag, node1, right2.Target));
        }
        else
        {
            // non adjacent: swap B with E:
            // -:A [A] (A:B [B] B:C) [C] C:D [D] (D:E [E] E:F) [F] F:-
            // =>
            // -:A [A] (A:E [E] E:C [C] C:D) [D] D:B [B] B:F [F] F:-

            // add A:E
            _links.Add(new ChainLink<T>(newTag, left1.Source, node2));
            // add E:C
            _links.Add(new ChainLink<T>(newTag, node2, right1.Target));
            // add D:B
            _links.Add(new ChainLink<T>(newTag, left2.Source, node1));
            // add B:F
            _links.Add(new ChainLink<T>(newTag, node1, right2.Target));
        }

        // if newTag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLink(left1);
            RemoveLink(right1);
            RemoveLink(left2);
            RemoveLink(right2);
        }

        return true;
    }

    /// <summary>
    /// Swaps the specified ranges of nodes.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <param name="newTag">The new version tag.</param>
    /// <param name="first1Node">The first node of range 1.</param>
    /// <param name="last1Node">The last node of range 1.</param>
    /// <param name="first2Node">The first node of range 2.</param>
    /// <param name="last2Node">The last node of range 2.</param>
    /// <returns>
    /// True if swapped.
    /// </returns>
    /// <exception cref="InvalidOperationException">The two sequences to
    /// swap overlap.</exception>
    /// <exception cref="ArgumentNullException">tag or newTag or first1Node
    /// or last1Node or first2Node or last2Node</exception>
    public bool SwapRanges(string tag, string newTag,
        ChainNode<T> first1Node, ChainNode<T> last1Node,
        ChainNode<T> first2Node, ChainNode<T> last2Node)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(first1Node);
        ArgumentNullException.ThrowIfNull(first2Node);
        ArgumentNullException.ThrowIfNull(last1Node);
        ArgumentNullException.ThrowIfNull(last2Node);

        // nope if any of the sequences is not a range, or if they overlap
        List<ChainNode<T>>? range1 = GetRange(tag, first1Node, last1Node);
        List<ChainNode<T>>? range2 = GetRange(tag, first2Node, last2Node);
        if (range1 == null || range2 == null ||
            range1.Intersect(range2).Any())
        {
            return false;
        }

        // if sequence 2 is before sequence 1, swap them
        if (IsNodeAfter(tag, last1Node, first2Node))
        {
            (first1Node, last1Node, first2Node, last2Node) =
                (first2Node, last2Node, first1Node, last1Node);
        }

        // get left links of head nodes
        ChainLink<T>? left1 = GetNodePreviousLink(tag, first1Node);
        ChainLink<T>? right1 = GetNodeNextLink(tag, last1Node);
        ChainLink<T>? left2 = GetNodePreviousLink(tag, first2Node);
        ChainLink<T>? right2 = GetNodeNextLink(tag, last2Node);

        // nope if head nodes are not connected to any other node
        if (left1 == null || right1 == null || left2 == null || right2 == null)
            return false;

        // copy the source state into a new one except for left+right links
        AddVersion(tag, newTag, left1, right1, left2, right2);

        if (right1 == left2)
        {
            // adjacent: swap B:C with D:E:
            // -:A [A] (A:B [B] (B:C) [C] C:D) [D] D:E [E] E:F [F] F:-
            // =>
            // -:A [A] (A:D [D] D:E [E] E:C) [C] C:B [B] B:F [F] F:-
            // add A:D
            _links.Add(new ChainLink<T>(newTag, left1.Source, first2Node));
            // add E:B
            _links.Add(new ChainLink<T>(newTag, last2Node, first1Node));
            // add C:F
            _links.Add(new ChainLink<T>(newTag, last1Node, right2.Target));
        }
        else
        {
            // non adjacent: swap B:C with F:
            // -:A [A] (A:B [B] B:C) [C] C:D [D] D:E [E] (E:F [F] F:-)
            // =>
            // -:A [A] (A:F [F] F:D) [D] D:E [E] (E:B [B] B:C [C] C:-)
            // add A:F
            _links.Add(new ChainLink<T>(newTag, left1.Source, first2Node));
            // add F:D
            _links.Add(new ChainLink<T>(newTag, last2Node, right1.Target));
            // add E:B
            _links.Add(new ChainLink<T>(newTag, left2.Source, first1Node));
            // add C:G
            _links.Add(new ChainLink<T>(newTag, last1Node, right2.Target));
        }

        // if newTag is the same as tag, delete the old links
        if (tag == newTag)
        {
            RemoveLink(left1);
            RemoveLink(right1);
            RemoveLink(left2);
            RemoveLink(right2);
        }

        return true;
    }
    #endregion

    #region Version
    /// <summary>
    /// Adds the new version <paramref name="newTag"/> to the chain copying it
    /// from the version with the specified <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The source tag.</param>
    /// <param name="newTag">The new tag.</param>
    /// <param name="excludedLinks">The optional links to be excluded from the
    /// copy.</param>
    /// <exception cref="ArgumentNullException">tag or newTag</exception>
    public void AddVersion(string tag, string newTag,
        params ChainLink<T>?[] excludedLinks)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(newTag);

        // nope if tag is the same as newTag
        if (tag == newTag) return;

        // clone all the links of the specified tag into newTag
        HashSet<ChainLink<T>?> excluded = [.. excludedLinks];
        List<ChainLink<T>> newLinks = GetLinks(tag)
            .Where(l => !excluded.Contains(l))
            .Select(l => new ChainLink<T>(newTag, l.Source, l.Target))
            .ToList();

        // add newLinks unless there is a link with the same tag and nodes
        HashSet<(ChainNode<T>?, ChainNode<T>?)> existing =
            new(NodePairComparer.Instance);
        foreach (ChainLink<T> link in GetLinks(newTag))
            existing.Add((link.Source, link.Target));
        foreach (ChainLink<T> link in newLinks)
        {
            if (existing.Add((link.Source, link.Target))) _links.Add(link);
        }
    }

    /// <summary>
    /// Removes the version with the specified <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    public void RemoveVersion(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        RemoveLinks(GetLinks(tag));
    }

    /// <summary>
    /// Determines whether this chain contains the specified version.
    /// </summary>
    /// <param name="tag">The version tag.</param>
    /// <returns><c>true</c> if version is present; otherwise, <c>false</c>.
    /// </returns>
    public bool HasVersion(string tag)
    {
        return GetLinks(tag).Count > 0;
    }
    #endregion

    /// <summary>
    /// Clears this chain removing all the versions.
    /// </summary>
    public void Clear()
    {
        _nodes.Clear();
        _links.Clear();
        GlobalFeatures.Clear();
    }

    /// <summary>
    /// Builds the links which connect all the received nodes in their order.
    /// </summary>
    /// <param name="newTag">The new version tag to assign to the created links.
    /// </param>
    /// <param name="nodes">The nodes.</param>
    /// <returns>The links connecting all the nodes.</returns>
    /// <exception cref="ArgumentNullException">newTag or nodes</exception>
    public static IList<ChainLink<T>> BuildLinksFrom(string newTag,
        IList<ChainNode<T>> nodes)
    {
        ArgumentNullException.ThrowIfNull(newTag);
        ArgumentNullException.ThrowIfNull(nodes);

        if (nodes.Count < 2) return [];

        List<ChainLink<T>> links = [];
        for (int i = 0; i < nodes.Count - 1; i++)
        {
            links.Add(new ChainLink<T>(newTag, nodes[i], nodes[i + 1]));
        }
        return links;
    }

    /// <summary>
    /// Dumps this chain.
    /// </summary>
    /// <param name="dumpNode">The optional node dumper to use. If not specified,
    /// the node will be dumped via its data.</param>
    /// <returns>String.</returns>
    public string Dump(Func<ChainNode<T>, string>? dumpNode = null)
    {
        StringBuilder sb = new();
        foreach (string tag in GetDistinctTags())
        {
            sb.Append(tag).Append(": ");
            foreach (ChainNode<T> node in GetTagNodes(tag))
            {
                if (dumpNode != null) sb.Append(dumpNode(node));
                else sb.Append(node.Data);
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>
    /// Converts to string.
    /// </summary>
    /// <returns>string</returns>
    public override string ToString()
    {
        IList<string> tags = GetDistinctTags();
        return $"N={_nodes.Count} L={_links.Count}" +
            (tags.Count > 0
            ? $" V: {string.Join(", ", GetDistinctTags())}"
            : "");
    }
}

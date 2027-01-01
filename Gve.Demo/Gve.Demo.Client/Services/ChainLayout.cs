using Gve.Text;
using System.Globalization;

namespace Gve.Demo.Client.Services;

/// <summary>
/// A unit in the chain diagram: a node, or a run of nodes always connected
/// in the same way, or the head or tail terminal.
/// </summary>
public sealed class LayoutUnit
{
    /// <summary>Gets the unit's key.</summary>
    public required string Key { get; init; }

    /// <summary>Gets the nodes; empty for head and tail.</summary>
    public required IReadOnlyList<ChainNode<char>> Nodes { get; init; }

    /// <summary>Gets the unit's width.</summary>
    public required double Width { get; init; }

    /// <summary>Gets the label with the IDs of the nodes.</summary>
    public string IdLabel { get; init; } = "";

    /// <summary>Gets or sets the row number.</summary>
    public int Row { get; set; } = -1;

    /// <summary>Gets or sets the lane number: 0 is the base lane, while
    /// other lanes are stacked above it.</summary>
    public int Lane { get; set; }

    /// <summary>Gets or sets the left coordinate.</summary>
    public double X { get; set; }

    /// <summary>Gets or sets the top coordinate.</summary>
    public double Y { get; set; }

    /// <summary>Gets the right coordinate.</summary>
    public double Right => X + Width;

    /// <summary>Gets a value indicating whether this is the head or tail.
    /// </summary>
    public bool IsTerminal => Nodes.Count == 0;
}

/// <summary>
/// An edge in the chain diagram.
/// </summary>
/// <param name="Source">The source unit.</param>
/// <param name="Target">The target unit.</param>
/// <param name="Data">The chain's edge, limited to the shown versions.
/// </param>
/// <param name="IsShared">True if all the shown versions have this edge.
/// </param>
public sealed record LayoutEdge(LayoutUnit Source, LayoutUnit Target,
    ChainEdge Data, bool IsShared)
{
    /// <summary>Gets or sets the SVG path data.</summary>
    public string Path { get; set; } = "";

    /// <summary>Gets or sets the label's X coordinate.</summary>
    public double LabelX { get; set; }

    /// <summary>Gets or sets the label's Y coordinate.</summary>
    public double LabelY { get; set; }
}

/// <summary>
/// Options for <see cref="ChainLayout"/>.
/// </summary>
/// <param name="MergeRuns">True to merge nodes which are always connected in
/// the same way into a single unit.</param>
/// <param name="MaxRowWidth">The maximum width of a row of text.</param>
public sealed record ChainLayoutOptions(bool MergeRuns, double MaxRowWidth);

/// <summary>
/// Layout of the chain diagram. The nodes of the first version flow like a
/// text, in rows which end at line breaks or when the maximum width is
/// reached. Nodes added by later versions are stacked above the place where
/// they are inserted, like interlinear additions in a manuscript.
/// </summary>
public sealed class ChainLayout
{
    /// <summary>The height of units.</summary>
    public const double UNIT_HEIGHT = 36;

    /// <summary>The width of a character.</summary>
    public const double CHAR_WIDTH = 10;

    private const double LANE_HEIGHT = UNIT_HEIGHT + 24;
    private const double ROW_GAP = 44;
    private const double GAP = 54;
    private const double PADDING = 7;
    private const int MIN_SPLIT_RUN = 24;
    private const int MAX_RUN = 40;

    private readonly Dictionary<int, LayoutUnit> _unitsByNode = [];
    private readonly Dictionary<(int, int), List<(double, double)>> _busy = [];
    private readonly List<LayoutUnit> _units = [];
    private readonly List<LayoutEdge> _edges = [];
    private readonly List<LayoutUnit> _baseLane = [];
    private Dictionary<LayoutUnit, int> _baseIndexes = [];
    private readonly Dictionary<int, double> _wrapY = [];
    private readonly LayoutUnit _head;
    private readonly LayoutUnit _tail;

    /// <summary>Gets the units.</summary>
    public IReadOnlyList<LayoutUnit> Units => _units;

    /// <summary>Gets the edges connecting units.</summary>
    public IReadOnlyList<LayoutEdge> Edges => _edges;

    /// <summary>Gets the total count of shown nodes.</summary>
    public int NodeCount => _unitsByNode.Count;

    /// <summary>
    /// Builds the layout.
    /// </summary>
    /// <param name="result">The result to display.</param>
    /// <param name="tags">The tags of the versions to display.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">any argument</exception>
    public ChainLayout(SnapshotResult result, IReadOnlySet<string> tags,
        ChainLayoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(options);

        List<SnapshotVersion> versions =
            [.. result.Versions.Where(v => tags.Contains(v.Tag))];
        List<ChainEdge> edges = [.. result.Edges
            .Select(e => e with
            {
                Tags = [.. e.Tags.Where(tags.Contains)],
                PathTags = e.PathTags.Where(tags.Contains).ToHashSet()
            })
            .Where(e => e.Tags.Count > 0)];

        _head = new LayoutUnit { Key = "head", Nodes = [], Width = 28 };
        _tail = new LayoutUnit { Key = "tail", Nodes = [], Width = 28 };

        if (versions.Count > 0)
        {
            BuildUnits(result, versions, edges, options.MergeRuns);
            PlaceBaseLane(versions[0], options.MaxRowWidth);
            PlaceOthers(versions, edges);
            _units.AddRange([_head, _tail, .. _unitsByNode.Values.Distinct()]);

            foreach (ChainEdge edge in edges)
            {
                LayoutUnit source = edge.SourceId == 0
                    ? _head : _unitsByNode[edge.SourceId];
                LayoutUnit target = edge.TargetId == 0
                    ? _tail : _unitsByNode[edge.TargetId];
                // skip edges inside a run
                if (source == target) continue;
                _edges.Add(new LayoutEdge(source, target, edge,
                    edge.Tags.Count == versions.Count));
            }

            SetRowCoordinates();
            RouteEdges();
        }
    }

    /// <summary>
    /// Gets the unit including the node with the specified ID.
    /// </summary>
    /// <param name="nodeId">The node ID.</param>
    /// <returns>Unit or null if the node is not shown.</returns>
    public LayoutUnit? GetUnit(int nodeId) =>
        _unitsByNode.GetValueOrDefault(nodeId);

    #region Units
    private void BuildUnits(SnapshotResult result,
        List<SnapshotVersion> versions, List<ChainEdge> edges, bool merge)
    {
        ILookup<int, ChainEdge> outgoing = edges.ToLookup(e => e.SourceId);
        ILookup<int, ChainEdge> incoming = edges.ToLookup(e => e.TargetId);

        // paths come first, so that runs are built from their start; then,
        // add nodes which are linked but do not belong to any path
        IEnumerable<ChainNode<char>> nodes = versions
            .SelectMany(v => v.Nodes)
            .Concat(edges.SelectMany(e => new[] { e.SourceId, e.TargetId })
                .Where(id => id != 0)
                .Select(id => result.GetNode(id)!));

        foreach (ChainNode<char> node in nodes)
        {
            if (_unitsByNode.ContainsKey(node.Id)) continue;

            List<ChainNode<char>> run = [node];
            // long runs are split, possibly at the end of a word
            while (merge && run[^1].Data != '\n' && run.Count < MAX_RUN &&
                (run.Count < MIN_SPLIT_RUN || run[^1].Data != ' '))
            {
                List<ChainEdge> next = [.. outgoing[run[^1].Id].Take(2)];
                if (next.Count != 1 || next[0].TargetId == 0 ||
                    incoming[next[0].TargetId].Take(2).Count() != 1 ||
                    _unitsByNode.ContainsKey(next[0].TargetId))
                {
                    break;
                }
                // off-path nodes might be circularly linked
                ChainNode<char> target = result.GetNode(next[0].TargetId)!;
                if (run.Contains(target)) break;
                run.Add(target);
            }

            string idLabel = GetIdLabel(run);
            LayoutUnit unit = new()
            {
                Key = $"n{node.Id}",
                Nodes = run,
                IdLabel = idLabel,
                Width = Math.Max(Math.Max(run.Count * CHAR_WIDTH,
                    idLabel.Length * 5.6) + PADDING * 2, 30)
            };
            foreach (ChainNode<char> n in run) _unitsByNode[n.Id] = unit;
        }
    }

    private static string GetIdLabel(List<ChainNode<char>> run)
    {
        if (run.Count == 1)
            return run[0].Id.ToString(CultureInfo.InvariantCulture);
        bool consecutive = run.Zip(run.Skip(1))
            .All(p => p.Second.Id == p.First.Id + 1);
        return $"{run[0].Id}{(consecutive ? "\u2013" : "\u2026")}{run[^1].Id}";
    }
    #endregion

    #region Placement
    private void PlaceBaseLane(SnapshotVersion version, double maxWidth)
    {
        int row = 0;
        double x = 0;
        LayoutUnit? last = null;

        foreach (LayoutUnit unit in version.Nodes
            .Select(n => _unitsByNode[n.Id]).Distinct()
            .Prepend(_head).Append(_tail))
        {
            if (last != null && !last.IsTerminal && unit != _tail &&
                (last.Nodes[^1].Data == '\n' || x + unit.Width > maxWidth))
            {
                row++;
                x = 0;
            }
            Place(unit, row, 0, x);
            _baseLane.Add(unit);
            x = unit.Right + GAP;
            last = unit;
        }
    }

    private void Place(LayoutUnit unit, int row, int lane, double x)
    {
        unit.Row = row;
        unit.Lane = lane;
        unit.X = x;
        if (!_busy.TryGetValue((row, lane), out List<(double, double)>? spans))
            _busy[(row, lane)] = spans = [];
        spans.Add((x, unit.Right));
    }

    private bool IsFree(int row, int lane, double left, double right) =>
        !_busy.TryGetValue((row, lane), out List<(double, double)>? spans) ||
        spans.TrueForAll(s => right + GAP <= s.Item1 || left >= s.Item2 + GAP);

    private void PlaceAfter(LayoutUnit unit, LayoutUnit previous,
        LayoutUnit? replaced = null)
    {
        int row = previous.Row, lane = previous.Lane;
        double x = previous.Right + GAP;

        if (lane == 0)
        {
            // above the unit which follows in the base lane
            int i = _baseLane.IndexOf(previous);
            if (i + 1 < _baseLane.Count)
            {
                row = _baseLane[i + 1].Row;
                x = _baseLane[i + 1].X;
            }
            lane = 1;
        }

        // a replacement goes above the first of the nodes it replaces
        if (replaced?.Row > -1)
        {
            row = replaced.Row;
            x = replaced.X;
            lane = replaced.Lane + 1;
        }

        while (!IsFree(row, lane, x, x + unit.Width)) lane++;
        Place(unit, row, lane, x);
    }

    private void PlaceOthers(List<SnapshotVersion> versions,
        List<ChainEdge> edges)
    {
        foreach (SnapshotVersion version in versions.Skip(1))
        {
            LayoutUnit previous = _head;
            LayoutUnit? replaced =
                version.Step?.Type == OperationType.Replace &&
                version.DeletedNodes.Count > 0
                ? GetUnit(version.DeletedNodes[0].Id) : null;

            foreach (ChainNode<char> node in version.Nodes)
            {
                LayoutUnit unit = _unitsByNode[node.Id];
                if (unit.Row < 0)
                {
                    bool isFirst = node.SourceTag == version.Tag &&
                        previous.Nodes.FirstOrDefault()?.SourceTag
                            != version.Tag;
                    PlaceAfter(unit, previous, isFirst ? replaced : null);
                }
                previous = unit;
            }
        }

        // nodes which are linked but do not belong to any shown path
        bool placed;
        do
        {
            placed = false;
            foreach (ChainEdge edge in edges.Where(e => e.TargetId != 0))
            {
                LayoutUnit target = _unitsByNode[edge.TargetId];
                if (target.Row > -1) continue;
                LayoutUnit source = edge.SourceId == 0
                    ? _head : _unitsByNode[edge.SourceId];
                if (source.Row < 0) continue;
                PlaceAfter(target, source);
                placed = true;
            }
        } while (placed);

        foreach (LayoutUnit unit in _unitsByNode.Values
            .Where(u => u.Row < 0))
        {
            PlaceAfter(unit, _head);
        }
    }

    private bool IsNextInBase(LayoutUnit source, LayoutUnit target) =>
        source.Lane == 0 && target.Lane == 0 &&
        _baseIndexes[source] + 1 == _baseIndexes[target];

    private static double GetArcDepth(LayoutUnit source, LayoutUnit target) =>
        22 + Math.Min(64, Math.Abs(target.X - source.X) * 0.1);

    private void SetRowCoordinates()
    {
        _baseIndexes = _baseLane.Select((u, i) => (u, i))
            .ToDictionary(p => p.u, p => p.i);

        // arcs below the base lane need additional space
        Dictionary<int, double> depths = [];
        foreach (LayoutEdge e in _edges.Where(e => e.Source.Row == e.Target.Row
            && e.Source.Lane == 0 && e.Target.Lane == 0
            && !IsNextInBase(e.Source, e.Target)))
        {
            depths[e.Source.Row] = Math.Max(
                depths.GetValueOrDefault(e.Source.Row),
                GetArcDepth(e.Source, e.Target));
        }

        double y = 0;
        foreach (IGrouping<int, LayoutUnit> row in _units
            .GroupBy(u => u.Row).OrderBy(g => g.Key))
        {
            double baseY = y + row.Max(u => u.Lane) * LANE_HEIGHT;
            foreach (LayoutUnit unit in row)
                unit.Y = baseY - unit.Lane * LANE_HEIGHT;
            double bottom = baseY + UNIT_HEIGHT +
                depths.GetValueOrDefault(row.Key);
            _wrapY[row.Key] = bottom + 14;
            y = bottom + ROW_GAP;
        }
    }
    #endregion

    #region Routing
    private static string N(double n) =>
        n.ToString("0.#", CultureInfo.InvariantCulture);

    private static void SetCurve(LayoutEdge edge, double x1, double y1,
        double cx1, double cy1, double cx2, double cy2, double x2, double y2,
        double labelAt = 0.5)
    {
        edge.Path = $"M{N(x1)} {N(y1)}C{N(cx1)} {N(cy1)} " +
            $"{N(cx2)} {N(cy2)} {N(x2)} {N(y2)}";
        edge.LabelX = GetPoint(x1, cx1, cx2, x2);
        edge.LabelY = GetPoint(y1, cy1, cy2, y2);

        double GetPoint(double a, double b, double c, double d)
        {
            double t = labelAt, u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c +
                t * t * t * d;
        }
    }

    private void RouteEdge(LayoutEdge edge)
    {
        LayoutUnit s = edge.Source, t = edge.Target;
        double sy = s.Y + UNIT_HEIGHT / 2, ty = t.Y + UNIT_HEIGHT / 2;

        // adjacent in the base lane
        if (IsNextInBase(s, t))
        {
            if (s.Row == t.Row)
            {
                edge.Path = $"M{N(s.Right)} {N(sy)}L{N(t.X)} {N(ty)}";
                edge.LabelX = (s.Right + t.X) / 2;
                edge.LabelY = (sy + ty) / 2 - 7;
            }
            else
            {
                // go back to the start of the next row
                double y = _wrapY[s.Row];
                edge.Path = $"M{N(s.Right)} {N(sy)}h6q8 0 8 8" +
                    $"V{N(y - 8)}q0 8 -8 8H{N(t.X - 12)}q-8 0 -8 8" +
                    $"V{N(ty - 8)}q0 8 8 8H{N(t.X)}";
                edge.LabelX = t.X - 20;
                edge.LabelY = (y + ty) / 2;
            }
            return;
        }

        if (s.Row == t.Row && s.Lane == t.Lane &&
            (s.Lane == 0 || t.X < s.Right || t.X - s.Right > GAP * 1.2))
        {
            // arc below the base lane or above other lanes
            double depth = GetArcDepth(s, t);
            double y = s.Lane == 0 ? s.Y + UNIT_HEIGHT : s.Y;
            double cy = y + (s.Lane == 0 ? depth : -Math.Min(depth, 30)) * 4 / 3;
            bool forward = t.X > s.X;
            double x1 = s.X + s.Width * (forward ? 0.7 : 0.3);
            double x2 = t.X + t.Width * (forward ? 0.3 : 0.7);
            SetCurve(edge, x1, y, x1 + (x2 - x1) * 0.1, cy,
                x2 - (x2 - x1) * 0.1, cy, x2, y);
        }
        else if (s.Row == t.Row && t.X >= s.Right + 12)
        {
            // keep the label next to the upper unit, where links diverge
            double c = Math.Clamp((t.X - s.Right) / 2, 18, 80);
            SetCurve(edge, s.Right, sy, s.Right + c, sy,
                t.X - c, ty, t.X, ty, s.Lane > t.Lane ? 0.35 : 0.65);
        }
        else
        {
            bool down = t.Y > s.Y;
            // prefer a straight vertical link when units overlap
            double x1 = s.X + s.Width * 0.7;
            double x2 = Math.Clamp(x1, t.X + 8, t.Right - 8);
            double y1 = down ? s.Y + UNIT_HEIGHT : s.Y;
            double y2 = down ? t.Y : t.Y + UNIT_HEIGHT;
            double c = Math.Max(24, Math.Abs(y2 - y1) / 2);
            if (!down) c = -c;
            SetCurve(edge, x1, y1, x1, y1 + c, x2, y2 - c, x2, y2);
        }
    }

    private void RouteEdges()
    {
        foreach (LayoutEdge edge in _edges) RouteEdge(edge);
    }

    /// <summary>
    /// Moves a unit by the specified offset, updating its edges.
    /// </summary>
    /// <param name="key">The unit's key.</param>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    /// <exception cref="ArgumentNullException">key</exception>
    public void Move(string key, double dx, double dy)
    {
        ArgumentNullException.ThrowIfNull(key);

        LayoutUnit? unit = _units.Find(u => u.Key == key);
        if (unit == null || !double.IsFinite(dx) || !double.IsFinite(dy))
            return;

        unit.X += dx;
        unit.Y += dy;
        foreach (LayoutEdge edge in _edges
            .Where(e => e.Source == unit || e.Target == unit))
        {
            RouteEdge(edge);
        }
    }
    #endregion
}

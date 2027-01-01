using Gve.Text;
using System.Globalization;

namespace Gve.Demo.Client.Services;

/// <summary>
/// Executes operations on a base text, and collects from the resulting chain
/// the data to be displayed.
/// </summary>
public static class SnapshotRunner
{
    /// <summary>
    /// The tag of the base text version.
    /// </summary>
    public const string BASE_TAG = "v0";

    private static string GetColor(int index)
    {
        // the golden angle maximizes the distance among consecutive hues
        double hue = (215 + index * 137.508) % 360;
        // yellows and greens look lighter than other hues
        int lightness = hue is > 40 and < 190 ? 32 : 46;
        return string.Create(CultureInfo.InvariantCulture,
            $"hsl({hue:0}, 75%, {lightness}%)");
    }

    /// <summary>
    /// Gets all the nodes in the path of the specified version. This is
    /// equivalent to <see cref="Chain{T}.GetTagNodes"/>, but it scans links
    /// only once rather than once per node.
    /// </summary>
    private static List<ChainNode<char>> GetPath(Chain<char> chain, string tag)
    {
        Dictionary<int, ChainNode<char>?> targets = [];
        foreach (ChainLink<char> link in chain.Links)
        {
            // the first link wins, like in chain
            if (link.Tag == tag)
                targets.TryAdd(link.Source?.Id ?? 0, link.Target);
        }

        List<ChainNode<char>> nodes = [];
        HashSet<int> visited = [];
        ChainNode<char>? node = targets.GetValueOrDefault(0);
        while (node != null)
        {
            if (!visited.Add(node.Id))
            {
                throw new InvalidOperationException(
                    $"Circular path in version {tag} at node {node}");
            }
            nodes.Add(node);
            node = targets.GetValueOrDefault(node.Id);
        }
        return nodes;
    }

    private static HashSet<(int, int)> GetPathLinks(
        IReadOnlyList<ChainNode<char>> nodes)
    {
        HashSet<(int, int)> links = [];
        int source = 0;
        foreach (ChainNode<char> node in nodes)
        {
            links.Add((source, node.Id));
            source = node.Id;
        }
        if (source != 0) links.Add((source, 0));
        return links;
    }

    /// <summary>
    /// Executes the specified operations.
    /// </summary>
    /// <param name="text">The base text.</param>
    /// <param name="operations">The operations.</param>
    /// <param name="noTraceFeatures">True to avoid adding trace features.
    /// </param>
    /// <returns>Result.</returns>
    /// <exception cref="ArgumentNullException">text or operations</exception>
    public static SnapshotResult Run(string text,
        IEnumerable<CharChainOperation> operations,
        bool noTraceFeatures = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(operations);

        ChainOperationContext<char> context = new();
        context.Chain.AppendRange("", BASE_TAG, [.. text.Select(c =>
            new ChainNode<char>(c, $"{(char.IsWhiteSpace(c) ? '_' : c)}"))]);
        context.LastTag = BASE_TAG;
        context.Chain.GlobalFeatures.Set(BASE_TAG, []);

        // execute
        List<SnapshotStep> steps = [];
        IReadOnlyList<ChainNode<char>> previous =
            GetPath(context.Chain, BASE_TAG);
        foreach (CharChainOperation op in operations)
        {
            op.NoTraceFeatures = noTraceFeatures;
            string inputTag = op.GetTags(context).inputTag;
            List<ChainNode<char>> input = GetPath(context.Chain, inputTag);

            op.Execute(context);

            ChainOperationContextStep step = context.Steps[^1];
            List<ChainNode<char>> output =
                GetPath(context.Chain, step.OutputTag);
            steps.Add(new SnapshotStep(steps.Count + 1, step, op,
                previous, input, output));
            previous = output;
        }
        context.SyncNodeFeaturesToChain();

        // collect versions
        List<SnapshotVersion> versions = [];
        Dictionary<string, HashSet<(int, int)>> pathLinks = [];
        ILookup<string, ChainLink<char>> linksByTag =
            context.Chain.Links.ToLookup(l => l.Tag);
        ILookup<string, ChainNode<char>> nodesByTag =
            context.Chain.Nodes.ToLookup(n => n.SourceTag);

        foreach (string tag in steps.Select(s => s.OutputTag)
            .Prepend(BASE_TAG).Distinct())
        {
            List<ChainNode<char>> nodes = GetPath(context.Chain, tag);
            HashSet<int> ids = [.. nodes.Select(n => n.Id)];
            SnapshotStep? step = steps.FindLast(s => s.OutputTag == tag);
            HashSet<(int, int)> path = GetPathLinks(nodes);
            pathLinks[tag] = path;
            IList<OperationFeature> features =
                context.Chain.GlobalFeatures.Get(tag);

            versions.Add(new SnapshotVersion
            {
                Tag = tag,
                Index = versions.Count,
                Color = GetColor(versions.Count),
                StageName = features.FirstOrDefault(
                    f => f.Name == OperationFeature.F_VERSION)?.Value,
                Nodes = nodes,
                NodeIds = ids,
                Step = step,
                LinkCount = linksByTag[tag].Count(),
                OffPathLinkCount = linksByTag[tag].Count(l => !path.Contains(
                    (l.Source?.Id ?? 0, l.Target?.Id ?? 0))),
                NewNodeCount = nodesByTag[tag].Count(),
                DeletedNodes = [.. step?.InputNodes
                    .Where(n => !ids.Contains(n.Id)) ?? []],
                Features = [.. features]
            });
        }

        // group links
        Dictionary<string, int> order = versions.ToDictionary(
            v => v.Tag, v => v.Index);
        List<ChainEdge> edges = [.. context.Chain.Links
            .GroupBy(l => (Source: l.Source?.Id ?? 0,
                Target: l.Target?.Id ?? 0))
            .Select(g =>
            {
                List<string> tags = [.. g.Select(l => l.Tag).Distinct()
                    .Where(order.ContainsKey).OrderBy(t => order[t])];
                return new ChainEdge(g.Key.Source, g.Key.Target, tags,
                    tags.Where(t => pathLinks[t].Contains(g.Key))
                        .ToHashSet());
            })
            .Where(e => e.Tags.Count > 0)];

        return new SnapshotResult(context, versions, steps, edges);
    }
}

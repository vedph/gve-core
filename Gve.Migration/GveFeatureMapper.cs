using Fusi.Tools;
using Gve.Text;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Collects the features to be rendered, and renders them into elements using
/// the mappings in the renderer context.
/// </summary>
internal sealed class GveFeatureMapper
{
    /// <summary>
    /// The name of the computed feature with the group of an operation.
    /// </summary>
    public const string F_GROUP = "group";

    /// <summary>
    /// The name of the computed feature with the tag of the version used as
    /// the input of an operation.
    /// </summary>
    public const string F_INPUT_VERSION = "input-version";

    /// <summary>
    /// The name of the computed feature with the tag of the version got as
    /// the output of an operation.
    /// </summary>
    public const string F_OUTPUT_VERSION = "output-version";

    /// <summary>
    /// The name of the computed feature with the tag of the nearest stage
    /// a version derives from, or of the base text.
    /// </summary>
    public const string F_PREVIOUS_VERSION = "previous-version";

    /// <summary>
    /// The name of the computed feature with the name of the nearest stage
    /// a version derives from. There is none for the base text.
    /// </summary>
    public const string F_PREVIOUS_STAGE = "previous-stage";

    private readonly GveRendererContext _context;
    private readonly ILookup<GveFeatureTarget, GveFeatureMapping> _mappings;
    private readonly Dictionary<string, CharChainOperation> _operations = [];
    private readonly Dictionary<string, OperationSource> _sources = [];
    private readonly Dictionary<string, ChainOperationContextStep> _steps = [];

    public GveFeatureMapper(GveRendererContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        _mappings = context.FeatureMappings.ToLookup(m => m.Target);
        if (_mappings.Count == 0) return;

        foreach (CharChainOperation operation in context.Operations ?? [])
        {
            _operations.TryAdd(operation.Id, operation);
            // sources are projected into features as strings
            foreach (OperationSource source in operation.Sources)
                _sources.TryAdd(source.ToString(), source);
        }
        foreach (ChainOperationContextStep step in context.OpContext?.Steps ?? [])
            _steps.TryAdd(step.Operation.Id, step);
    }

    /// <summary>
    /// Determines whether there is any mapping for the specified target.
    /// </summary>
    public bool HasMappings(GveFeatureTarget target) =>
        _mappings.Contains(target);

    // trace features and operation IDs are internal data
    private IEnumerable<GveRenderedFeature> GetFeatures(
        IEnumerable<StringPair> features) => features
        .Where(f => !string.IsNullOrEmpty(f.Name)
            && !f.Name.StartsWith(OperationFeature.F_TRACE_PREFIX,
                StringComparison.Ordinal)
            && f.Name != OperationMetadata.OPID_KEY)
        .Select(f => new GveRenderedFeature(f.Name!, f.Value,
            f.Name == OperationMetadata.SOURCE_KEY && f.Value != null
                ? _sources.GetValueOrDefault(f.Value) : null));

    // in trees, a feature without value has an empty value
    private IEnumerable<GveRenderedFeature> GetTextFeatures(
        IEnumerable<StringPair> features) => GetFeatures(features)
        .Select(f => f.Value?.Length == 0 ? f with { Value = null } : f);

    private List<GveRenderedFeature> GetOperationFeatures(
        CharChainOperation operation)
    {
        // a negated feature just removes others
        List<GveRenderedFeature> features = [.. GetFeatures(
            operation.Features.Where(f => !f.IsNegated))];

        if (operation.Rank != 0 && !features.Exists(
            f => f.Name == OperationMetadata.RANK_KEY))
        {
            features.Add(new GveRenderedFeature(
                OperationMetadata.RANK_KEY, $"{operation.Rank}"));
        }
        features.AddRange(operation.Sources.Select(s => new GveRenderedFeature(
            OperationMetadata.SOURCE_KEY, s.ToString(), s)));

        if (!string.IsNullOrEmpty(operation.GroupId))
        {
            features.Add(new GveRenderedFeature(F_GROUP, operation.GroupId,
                IsComputed: true));
        }
        if (_steps.TryGetValue(operation.Id, out ChainOperationContextStep? step))
        {
            features.Add(new GveRenderedFeature(F_INPUT_VERSION, step.InputTag,
                IsComputed: true));
            features.Add(new GveRenderedFeature(F_OUTPUT_VERSION, step.OutputTag,
                IsComputed: true));
        }
        return features;
    }

    private static void Apply(XElement element,
        IEnumerable<GveFeatureMapping> mappings,
        IList<GveRenderedFeature> features, bool prepend = false,
        bool attributesOnly = false)
    {
        Dictionary<XName, (List<string> Values, string Separator)> attributes =
            [];
        List<XElement> elements = [];

        foreach (GveFeatureMapping mapping in mappings)
        {
            IList<GveRenderedFeature> selected = mapping.Select(features);
            if (mapping.AttributeName == null)
            {
                if (!attributesOnly)
                    elements.AddRange(mapping.GetElements(selected));
                continue;
            }
            foreach (string value in selected.Select(mapping.GetAttributeValue)
                .Where(v => v.Length > 0))
            {
                if (!attributes.TryGetValue(mapping.AttributeName,
                    out (List<string> Values, string Separator) entry))
                {
                    entry = ([], mapping.Separator);
                    attributes[mapping.AttributeName] = entry;
                }
                if (!entry.Values.Contains(value)) entry.Values.Add(value);
            }
        }

        foreach (KeyValuePair<XName, (List<string> Values, string Separator)> p
            in attributes)
        {
            if (element.Attribute(p.Key) != null)
            {
                throw new InvalidOperationException("Features cannot be " +
                    $"mapped to attribute {p.Key.LocalName} of element " +
                    $"{element.Name.LocalName}, because it is already used");
            }
            element.SetAttributeValue(p.Key,
                string.Join(p.Value.Separator, p.Value.Values));
        }

        if (prepend) element.AddFirst(elements);
        else element.Add(elements);
    }

    /// <summary>
    /// Adds the features of an operation to its element in the list.
    /// </summary>
    public void ApplyOperation(XElement element, CharChainOperation operation)
    {
        if (!HasMappings(GveFeatureTarget.Operation)) return;
        Apply(element, _mappings[GveFeatureTarget.Operation],
            GetOperationFeatures(operation));
    }

    /// <summary>
    /// Adds the features of operations to the elements of their changes.
    /// When a change is represented by many elements, all of them have its
    /// attributes, but only the first one has its elements.
    /// </summary>
    /// <param name="root">The root element, whose descendants are annotated
    /// with their change.</param>
    public void ApplyChanges(XElement root)
    {
        if (!HasMappings(GveFeatureTarget.Change)) return;

        HashSet<(string, GveChangeType)> done = [];
        Dictionary<string, List<GveRenderedFeature>> cache = [];

        foreach (XElement element in root.Descendants().ToList())
        {
            GveChange? change = element.Annotation<GveChange>();
            if (change == null || !_operations.TryGetValue(change.OperationId,
                out CharChainOperation? operation))
            {
                continue;
            }
            if (!cache.TryGetValue(operation.Id,
                out List<GveRenderedFeature>? features))
            {
                features = GetOperationFeatures(operation);
                cache[operation.Id] = features;
            }
            Apply(element, _mappings[GveFeatureTarget.Change]
                .Where(m => m.HasChange(change.Type)), features,
                attributesOnly: !done.Add((operation.Id, change.Type)));
        }
    }

    /// <summary>
    /// Adds the global features of a version to its element.
    /// </summary>
    public void ApplyVersion(XElement element, string tag)
    {
        if (!HasMappings(GveFeatureTarget.Version) || _context.OpContext == null)
            return;

        // the stage name is only that of this version, without those of its
        // ancestors
        List<GveRenderedFeature> features = [.. GetFeatures(
            _context.OpContext.Chain.GlobalFeatures.Get(tag))
            .Where(f => f.Name != OperationFeature.F_VERSION)];
        string? stage = GveTextTreeBuilder.GetStageName(_context.OpContext, tag);
        if (stage != null)
        {
            features.Insert(0, new GveRenderedFeature(
                OperationFeature.F_VERSION, stage.Length == 0 ? null : stage));
        }
        string? previous = GveTextTreeBuilder.GetStageSteps(
            _context.OpContext, tag).FirstOrDefault()?.InputTag;
        if (previous != null)
        {
            features.Add(new GveRenderedFeature(F_PREVIOUS_VERSION, previous,
                IsComputed: true));
            string? previousStage = GveTextTreeBuilder.GetStageName(
                _context.OpContext, previous);
            if (!string.IsNullOrEmpty(previousStage))
            {
                features.Add(new GveRenderedFeature(F_PREVIOUS_STAGE,
                    previousStage, IsComputed: true));
            }
        }
        Apply(element, _mappings[GveFeatureTarget.Version], features,
            prepend: true);
    }

    /// <summary>
    /// Gets a string representing all the features of a text which will be
    /// rendered, or null if none.
    /// </summary>
    public string? GetTextKey(IList<StringPair>? features)
    {
        if (features == null || !HasMappings(GveFeatureTarget.Text)) return null;

        List<GveRenderedFeature> all = [.. GetTextFeatures(features)];
        List<string> keys = [.. _mappings[GveFeatureTarget.Text]
            .SelectMany((m, i) => m.Select(all).Select(
                f => $"{i}\u0001{f.Name}\u0001{f.Value}"))];
        return keys.Count == 0 ? null : string.Join('\u0002', keys);
    }

    /// <summary>
    /// Adds the features of a text to the element wrapping it.
    /// </summary>
    public void ApplyText(XElement element, IList<StringPair>? features)
    {
        if (features == null) return;
        Apply(element, _mappings[GveFeatureTarget.Text],
            [.. GetTextFeatures(features)]);
    }
}

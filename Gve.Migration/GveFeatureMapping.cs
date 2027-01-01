using Gve.Text;
using Proteus.Core.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// The part of the output where features are rendered by a
/// <see cref="GveFeatureMapping"/>.
/// </summary>
public enum GveFeatureTarget
{
    /// <summary>
    /// The features of an operation, in the list of operations.</summary>
    Operation,

    /// <summary>
    /// The features of an operation, in the elements representing its changes
    /// in the text.</summary>
    Change,

    /// <summary>The global features of a version, in its element.</summary>
    Version,

    /// <summary>
    /// The features of the nodes of a version, in an element wrapping their
    /// text.</summary>
    Text
}

/// <summary>
/// A feature to be rendered.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Value">The value, or null for features without it.</param>
/// <param name="Source">The operation's source, when this is a source.</param>
/// <param name="IsComputed">True if this does not come from features, but
/// from other data. Computed features are selected only by their full name.
/// </param>
public sealed record GveRenderedFeature(string Name, string? Value,
    OperationSource? Source = null, bool IsComputed = false);

/// <summary>
/// A rule to select some features and render them either as an attribute or as
/// an element.
/// </summary>
public sealed partial class GveFeatureMapping
{
    private static readonly HashSet<string> _placeholders =
        ["name", "value", "id", "type", "rank", "note"];

    private readonly GveFeatureMappingOptions _options;
    private readonly XElement? _element;
    private readonly XElement? _wrapper;

    /// <summary>
    /// Gets the target.
    /// </summary>
    public GveFeatureTarget Target { get; }

    /// <summary>
    /// Gets the name of the attribute to render, or null if this renders
    /// elements.
    /// </summary>
    public XName? AttributeName { get; }

    /// <summary>
    /// Gets the separator between many values in the same attribute.
    /// </summary>
    public string Separator => _options.Separator ?? "";

    [GeneratedRegex(@"\{([^{}\s]+)\}")]
    private static partial Regex PlaceholderRegex();

    /// <summary>
    /// Initializes a new instance of the <see cref="GveFeatureMapping"/> class.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentNullException">options</exception>
    /// <exception cref="ArgumentException">invalid options</exception>
    public GveFeatureMapping(GveFeatureMappingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;

        Target = options.Target ?? throw new ArgumentException(
            "Missing Target in feature mapping", nameof(options));

        CheckNames(options.Names, nameof(options.Names));
        CheckNames(options.ExcludedNames, nameof(options.ExcludedNames));

        bool hasElement = !string.IsNullOrEmpty(options.Element);
        if (string.IsNullOrEmpty(options.Attribute) != hasElement)
        {
            throw new ArgumentException("A feature mapping requires either " +
                "Attribute or Element", nameof(options));
        }

        if (options.Changes != null && Target != GveFeatureTarget.Change)
        {
            throw new ArgumentException("Changes can only be used when Target " +
                "is Change", nameof(options));
        }

        if (hasElement)
        {
            _element = ParseTemplate(options.Element!, true);
            if (options.Value != null)
            {
                throw new ArgumentException("Value can only be used with " +
                    "Attribute", nameof(options));
            }
            if (options.Changes?.Contains(GveChangeType.Substitution) == true)
            {
                throw new ArgumentException("Only attributes can be added to " +
                    "substitutions", nameof(options));
            }
        }
        else
        {
            string name = options.Attribute!;
            GveNamespaceHelper.CheckNames(options, name);
            // unlike elements, attributes without prefix have no namespace
            AttributeName = name.Contains(':')
                ? options.ResolvePrefixedName(name) : XName.Get(name);
            CheckPlaceholders(options.Value);
        }

        if (!string.IsNullOrEmpty(options.Wrapper))
        {
            if (!hasElement)
            {
                throw new ArgumentException("Wrapper can only be used with " +
                    "Element", nameof(options));
            }
            _wrapper = ParseTemplate(options.Wrapper, false);
        }
    }

    private static void CheckNames(IList<string>? names, string option)
    {
        string? name = names?.FirstOrDefault(
            n => string.IsNullOrEmpty(n) || n.TrimEnd('*').Contains('*'));
        if (name != null)
        {
            throw new ArgumentException($"Invalid name \"{name}\" in {option}: " +
                "* is allowed only at its end", nameof(names));
        }
    }

    private static void CheckPlaceholders(string? text)
    {
        if (text == null) return;
        string? name = PlaceholderRegex().Matches(text)
            .Select(m => m.Groups[1].Value)
            .FirstOrDefault(n => !_placeholders.Contains(n));
        if (name != null)
        {
            throw new ArgumentException($"Unknown placeholder {{{name}}} in " +
                $"\"{text}\"", nameof(text));
        }
    }

    /// <summary>
    /// Parses the template of an element, where names without a prefix belong
    /// to TEI unless the template has its own default namespace.
    /// </summary>
    private XElement ParseTemplate(string xml, bool withPlaceholders)
    {
        NameTable table = new();
        XmlNamespaceManager manager = new(table);
        foreach (KeyValuePair<string, string> p in _options.Namespaces
            .Where(p => p.Key != "xml"))
        {
            manager.AddNamespace(p.Key, p.Value);
        }
        manager.AddNamespace("", NamespaceOptions.TEI.NamespaceName);

        XElement element;
        try
        {
            using XmlReader reader = XmlReader.Create(new StringReader(xml),
                new XmlReaderSettings { NameTable = table },
                new XmlParserContext(table, manager, null, XmlSpace.None));
            element = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new ArgumentException(
                $"Invalid XML in \"{xml}\": {ex.Message}", nameof(xml), ex);
        }

        if (withPlaceholders)
        {
            foreach (XAttribute a in element.DescendantsAndSelf().Attributes())
                CheckPlaceholders(a.Value);
            foreach (XText t in element.DescendantNodes().OfType<XText>())
                CheckPlaceholders(t.Value);
        }
        return element;
    }

    private static bool IsNameIn(GveRenderedFeature feature,
        IList<string> names) => names.Any(n => n[^1] == '*'
            ? !feature.IsComputed && feature.Name.StartsWith(
                n.TrimEnd('*'), StringComparison.Ordinal)
            : n == feature.Name);

    private string GetKey(GveRenderedFeature feature) =>
        feature.Source?.Id ?? feature.Value ?? _options.FlagValue ?? "";

    /// <summary>
    /// Determines whether this rule includes the elements for changes of the
    /// specified type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if included.</returns>
    public bool HasChange(GveChangeType type) =>
        _options.Changes?.Contains(type)
        ?? type != GveChangeType.Substitution;

    /// <summary>
    /// Selects the features to be rendered by this rule.
    /// </summary>
    /// <param name="features">The features.</param>
    /// <returns>Selected features, without duplicates.</returns>
    /// <exception cref="ArgumentNullException">features</exception>
    public IList<GveRenderedFeature> Select(
        IEnumerable<GveRenderedFeature> features)
    {
        ArgumentNullException.ThrowIfNull(features);

        IEnumerable<GveRenderedFeature> selected = features.Where(f =>
            (_options.Names == null
                ? !f.IsComputed : IsNameIn(f, _options.Names))
            && (_options.ExcludedNames == null
                || !IsNameIn(f, _options.ExcludedNames))
            && (_options.SourceTypes == null || (f.Source != null &&
                _options.SourceTypes.Contains(f.Source.Type ?? "")))
            && (!_options.MappedValuesOnly
                || _options.Values?.ContainsKey(GetKey(f)) == true))
            .DistinctBy(f => (f.Name, f.Value));

        return [.. _options.FirstOnly ? selected.Take(1) : selected];
    }

    private string Expand(string template, GveRenderedFeature feature)
    {
        string? mapped = null;
        _options.Values?.TryGetValue(GetKey(feature), out mapped);

        return PlaceholderRegex().Replace(template, m => m.Groups[1].Value switch
        {
            "name" => feature.Name,
            "value" => mapped ?? feature.Value ?? _options.FlagValue ?? "",
            "id" => feature.Source == null ? "" : mapped ?? feature.Source.Id,
            "type" => feature.Source?.Type ?? "",
            "rank" => feature.Source?.Rank > 0 ? $"{feature.Source.Rank}" : "",
            "note" => feature.Source?.Note ?? "",
            _ => m.Value
        });
    }

    /// <summary>
    /// Gets the value of the attribute for the specified feature.
    /// </summary>
    /// <param name="feature">The feature.</param>
    /// <returns>Value.</returns>
    /// <exception cref="ArgumentNullException">feature</exception>
    public string GetAttributeValue(GveRenderedFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return Expand(_options.Value ?? "{value}", feature);
    }

    private XElement GetElement(GveRenderedFeature feature)
    {
        XElement element = new(_element!);
        foreach (XAttribute a in element.DescendantsAndSelf().Attributes()
            .Where(a => !a.IsNamespaceDeclaration).ToList())
        {
            string value = Expand(a.Value, feature);
            // an attribute is omitted when there are no data for it
            if (value.Length == 0 && a.Value.Length > 0) a.Remove();
            else a.Value = value;
        }
        foreach (XText t in element.DescendantNodes().OfType<XText>().ToList())
            t.Value = Expand(t.Value, feature);
        return element;
    }

    /// <summary>
    /// Gets the elements for the specified features, inside their wrapper if
    /// any.
    /// </summary>
    /// <param name="features">The features, already selected.</param>
    /// <returns>Elements.</returns>
    /// <exception cref="ArgumentNullException">features</exception>
    /// <exception cref="InvalidOperationException">this rule renders
    /// attributes</exception>
    public IList<XElement> GetElements(IList<GveRenderedFeature> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        if (_element == null)
        {
            throw new InvalidOperationException(
                "This feature mapping has no element");
        }
        if (features.Count == 0) return [];

        List<XElement> elements = [.. features.Select(GetElement)];
        if (_wrapper == null) return elements;

        XElement wrapper = new(_wrapper);
        wrapper.Add(elements);
        return [wrapper];
    }
}

/// <summary>
/// Options for <see cref="GveFeatureMapping"/>.
/// </summary>
public class GveFeatureMappingOptions : NamespaceOptions
{
    /// <summary>
    /// Gets or sets the part of the output where features are rendered. This
    /// is required.
    /// </summary>
    public GveFeatureTarget? Target { get; set; }

    /// <summary>
    /// Gets or sets the names of the features to select. A name ending with
    /// <c>*</c> selects all the features starting with it. If null, all the
    /// features are selected.
    /// </summary>
    public IList<string>? Names { get; set; }

    /// <summary>
    /// Gets or sets the names of the features to exclude, in the same form of
    /// <see cref="Names"/>.
    /// </summary>
    public IList<string>? ExcludedNames { get; set; }

    /// <summary>
    /// Gets or sets the types of the sources to select. When set, only
    /// sources are selected.
    /// </summary>
    public HashSet<string>? SourceTypes { get; set; }

    /// <summary>
    /// Gets or sets the types of changes whose elements will have the
    /// features, when <see cref="Target"/> is
    /// <see cref="GveFeatureTarget.Change"/>. If null, these are deletions and
    /// insertions.
    /// </summary>
    public HashSet<GveChangeType>? Changes { get; set; }

    /// <summary>
    /// Gets or sets the name of the attribute to render features with. This is
    /// alternative to <see cref="Element"/>.
    /// </summary>
    public string? Attribute { get; set; }

    /// <summary>
    /// Gets or sets the template for the value of <see cref="Attribute"/>.
    /// If null, this is <c>{value}</c>. Placeholders are <c>{name}</c>,
    /// <c>{value}</c>, and for sources also <c>{id}</c>, <c>{type}</c>,
    /// <c>{rank}</c>, <c>{note}</c>.
    /// </summary>
    public string? Value { get; set; }

    /// <summary>
    /// Gets or sets the separator between the values of many features in the
    /// same attribute.
    /// </summary>
    public string? Separator { get; set; } = " ";

    /// <summary>
    /// Gets or sets the XML template of the element to render each feature
    /// with, having the same placeholders of <see cref="Value"/> in its text
    /// and attributes. This is alternative to <see cref="Attribute"/>.
    /// </summary>
    public string? Element { get; set; }

    /// <summary>
    /// Gets or sets the optional XML template of the element wrapping all the
    /// elements got from <see cref="Element"/>.
    /// </summary>
    public string? Wrapper { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether only the first of the selected
    /// features must be rendered. Use it when an attribute accepts a single
    /// value.
    /// </summary>
    public bool FirstOnly { get; set; }

    /// <summary>
    /// Gets or sets the map from the values of features to the values to
    /// render. For sources, the key is their ID. Values not found here are
    /// rendered as they are.
    /// </summary>
    public Dictionary<string, string>? Values { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether only the features whose value
    /// is in <see cref="Values"/> must be selected.
    /// </summary>
    public bool MappedValuesOnly { get; set; }

    /// <summary>
    /// Gets or sets the value used for the features without any value.
    /// </summary>
    public string? FlagValue { get; set; } = "true";

    /// <summary>
    /// Initializes a new instance of the
    /// <see cref="GveFeatureMappingOptions"/> class.
    /// </summary>
    public GveFeatureMappingOptions()
    {
        DefaultNsPrefix = "tei";
    }
}

using Fusi.Tools.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Proteus.Core.Text;
using Proteus.Rendering;
using Proteus.Rendering.Filters;
using Proteus.Text.Filters;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Gve.Migration;

/// <summary>
/// Factory for the rendering pipelines of snapshots, defined by a JSON
/// configuration. This has the following sections, all modeled as arrays of
/// objects with one or more space-separated <c>Keys</c>:
/// <list type="bullet">
/// <item><term>TextTreeFilters</term><description>tree filters, each with its
/// <c>Id</c> and <c>Options</c>. Filters working on a single version are
/// automatically applied to each version.</description></item>
/// <item><term>TextTreeRenderers</term><description>tree renderers, each with
/// its <c>Id</c> and <c>Options</c>. Composite renderers also have an
/// <c>InnerKey</c> option with the key of the renderer to be used for each
/// version.</description></item>
/// <item><term>TextFilters</term><description>text filters, each with its
/// <c>Id</c> and <c>Options</c>.</description></item>
/// <item><term>FeatureMappings</term><description>rules to select features
/// and render them, each with the <c>Options</c> specified by
/// <see cref="GveFeatureMappingOptions"/>.</description></item>
/// <item><term>DocumentTemplates</term><description>document templates, each
/// with a <c>Template</c> property equal to an array of lines.</description>
/// </item>
/// <item><term>Flavors</term><description>the flavors, each with the
/// <c>Options</c> specified by <see cref="GveFlavorOptions"/>, which refer to
/// the above components by their keys.</description></item>
/// </list>
/// <para>Any reference to a missing key or component, and any unknown option,
/// is an error.</para>
/// </summary>
/// <seealso cref="ComponentFactory" />
public sealed class GveRenderingFactory : ComponentFactory, IDisposable
{
    private const string INNER_KEY = "InnerKey";

    /// <summary>
    /// The key of the default flavor.
    /// </summary>
    public const string DEFAULT_FLAVOR = "default";

    /// <summary>
    /// Initializes a new instance of the <see cref="GveRenderingFactory"/>
    /// class.
    /// </summary>
    /// <param name="host">The host.</param>
    public GveRenderingFactory(IHost host) : base(host)
    {
    }

    /// <summary>
    /// Gets the preset configuration, including some ready-made flavors.
    /// </summary>
    /// <returns>JSON code.</returns>
    public static string GetPresetConfiguration()
    {
        using Stream stream = typeof(GveRenderingFactory).Assembly
            .GetManifestResourceStream("Gve.Migration.Assets.Flavors.json")!;
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Creates a factory for the specified configuration.
    /// </summary>
    /// <param name="json">The JSON configuration, or null to use the preset
    /// one.</param>
    /// <param name="additionalAssemblies">The assemblies with additional
    /// components, if any.</param>
    /// <returns>Factory.</returns>
    public static GveRenderingFactory Create(string? json = null,
        params Assembly[] additionalAssemblies)
    {
        json ??= GetPresetConfiguration();
        return new GveRenderingFactory(new HostBuilder()
            .ConfigureServices((_, services) =>
                ConfigureServices(services, additionalAssemblies))
            .ConfigureAppConfiguration((_, builder) => builder.AddJsonStream(
                new MemoryStream(Encoding.UTF8.GetBytes(json))))
            .Build());
    }

    /// <summary>
    /// Configures the container services to use components from
    /// <c>Gve.Migration</c>, <c>Proteus.Rendering</c>, <c>Proteus.Text</c>,
    /// and the specified additional assemblies.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="additionalAssemblies">The additional assemblies.</param>
    /// <exception cref="ArgumentNullException">services</exception>
    public static void ConfigureServices(IServiceCollection services,
        params Assembly[] additionalAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        // additional assemblies come first, so that they can override the
        // standard components having the same tag
        Assembly[] assemblies =
        [.. new[]
            {
                additionalAssemblies ?? [],
                [
                    typeof(GveRenderingFactory).Assembly,
                    typeof(MergeLinearTextTreeFilter).Assembly,
                    typeof(ReplacerFilter).Assembly
                ]
            }.SelectMany(a => a).Distinct()
        ];

        foreach (Type it in new[]
        {
            typeof(ITextTreeFilter),
            typeof(ITextTreeRenderer<XElement>),
            typeof(ITextFilter)
        })
        {
            foreach (Type t in GetAssemblyConcreteTypes(assemblies, it))
                services.AddTransient(it, t);
        }
    }

    /// <summary>
    /// Checks the options read from the configuration, throwing an error for
    /// those which are not defined by the component.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="section">The configuration section.</param>
    /// <exception cref="ComponentFactoryException">unknown option</exception>
    protected override void OverrideOptions(object options,
        IConfigurationSection? section)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (section == null) return;

        HashSet<string> names = new(options.GetType().GetProperties()
            .Select(p => p.Name), StringComparer.OrdinalIgnoreCase)
            { INNER_KEY };
        string? unknown = section.GetChildren().Select(c => c.Key)
            .FirstOrDefault(k => !names.Contains(k));
        if (unknown != null)
        {
            throw new ComponentFactoryException(
                $"Unknown option \"{unknown}\" at {section.Path}");
        }
    }

    private T GetKeyedComponent<T>(string section, string key,
        out string? optionsPath) where T : class
    {
        ComponentFactoryConfigEntry entry = ComponentFactoryConfigEntry
            .ReadComponentEntries(Configuration, section)
            .FirstOrDefault(e => e.Keys?.Contains(key) == true)
            ?? throw new ComponentFactoryException(
                $"Key \"{key}\" not found in {section}");

        optionsPath = entry.OptionsPath;
        if (string.IsNullOrEmpty(entry.Tag))
        {
            throw new ComponentFactoryException(
                $"Missing Id for key \"{key}\" in {section}");
        }
        return GetComponent<T>(entry.Tag, entry.OptionsPath, true)!;
    }

    private string? GetInnerKey(string? optionsPath) => optionsPath == null
        ? null : Configuration[$"{optionsPath}:{INNER_KEY}"];

    private ITextTreeFilter GetTextTreeFilter(string key, bool hasText)
    {
        ITextTreeFilter filter = GetKeyedComponent<ITextTreeFilter>(
            "TextTreeFilters", key, out string? optionsPath);

        // without this, nodes with different features would be merged, and
        // only those of the first one would be rendered
        if (hasText && filter is MergeLinearTextTreeFilter && optionsPath != null)
        {
            string[]? features = Configuration.GetSection(
                optionsPath + ":Features").Get<string[]>();
            if (features != null
                && !features.Contains(GveRenderingPipeline.F_TEXT))
            {
                throw new ComponentFactoryException("Feature " +
                    $"{GveRenderingPipeline.F_TEXT} is required in the " +
                    $"Features of filter \"{key}\" to map text features");
            }
        }

        // filters work on a single tree, so apply them to each version
        return filter is IHasCompositeComponent<ITextTreeFilter>
            ? throw new ComponentFactoryException("Composite filters like " +
                $"\"{key}\" are not required: each filter is automatically " +
                "applied to all the versions")
            : new CompositeTextTreeFilter { Component = filter };
    }

    private ITextTreeRenderer<XElement> GetTextTreeRenderer(string key,
        bool inner = false)
    {
        ITextTreeRenderer<XElement> renderer =
            GetKeyedComponent<ITextTreeRenderer<XElement>>(
                "TextTreeRenderers", key, out string? optionsPath);

        if (renderer is IHasCompositeComponent<ITextTreeRenderer<XElement>> c)
        {
            if (inner)
            {
                throw new ComponentFactoryException(
                    $"Renderer \"{key}\" cannot be used for a single version");
            }
            string innerKey = GetInnerKey(optionsPath)
                ?? throw new ComponentFactoryException(
                    $"Missing option {INNER_KEY} for renderer \"{key}\"");
            c.Component = GetTextTreeRenderer(innerKey, true);
        }
        else if (!inner)
        {
            throw new ComponentFactoryException(
                $"Renderer \"{key}\" works on a single version only");
        }
        return renderer;
    }

    private string GetDocumentTemplate(string key)
    {
        IConfigurationSection section = FindSection("DocumentTemplates", key)
            ?? throw new ComponentFactoryException(
                $"Key \"{key}\" not found in DocumentTemplates");
        string[]? lines = section.GetSection("Template").Get<string[]>();
        return lines?.Length > 0
            ? string.Join('\n', lines)
            : throw new ComponentFactoryException(
                $"Empty template for key \"{key}\" in DocumentTemplates");
    }

    private static T GetOptions<T>(IConfigurationSection section,
        string description) where T : class, new()
    {
        try
        {
            return section.GetSection("Options").Get<T>(
                o => o.ErrorOnUnknownConfiguration = true) ?? new();
        }
        catch (InvalidOperationException ex)
        {
            throw new ComponentFactoryException(
                $"Invalid options for {description}: {ex.Message} " +
                ex.InnerException?.Message, ex);
        }
    }

    private GveFeatureMapping GetFeatureMapping(string key)
    {
        IConfigurationSection section = FindSection("FeatureMappings", key)
            ?? throw new ComponentFactoryException(
                $"Key \"{key}\" not found in FeatureMappings");

        string description = $"feature mapping \"{key}\"";
        try
        {
            return new GveFeatureMapping(
                GetOptions<GveFeatureMappingOptions>(section, description));
        }
        catch (ArgumentException ex)
        {
            throw new ComponentFactoryException(
                $"Invalid options for {description}: {ex.Message}", ex);
        }
    }

    private static string[] GetKeys(IConfigurationSection section) =>
        section["Keys"]?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];

    private IConfigurationSection? FindSection(string path, string key) =>
        Configuration.GetSection(path).GetChildren()
            .FirstOrDefault(s => GetKeys(s).Contains(key));

    /// <summary>
    /// Gets the keys of all the flavors.
    /// </summary>
    /// <returns>Keys, in the order of the configuration. When a flavor has
    /// many keys, they are all included.</returns>
    public IList<string> GetFlavorKeys() =>
        [.. Configuration.GetSection("Flavors").GetChildren()
            .SelectMany(GetKeys)];

    /// <summary>
    /// Gets a new pipeline for the specified flavor.
    /// </summary>
    /// <param name="key">The flavor key.</param>
    /// <returns>Pipeline.</returns>
    /// <exception cref="ArgumentNullException">key</exception>
    /// <exception cref="ComponentFactoryException">invalid configuration
    /// </exception>
    public GveRenderingPipeline GetPipeline(string key = DEFAULT_FLAVOR)
    {
        ArgumentNullException.ThrowIfNull(key);

        IConfigurationSection section = FindSection("Flavors", key)
            ?? throw new ComponentFactoryException(
                $"Key \"{key}\" not found in Flavors");

        GveFlavorOptions options = GetOptions<GveFlavorOptions>(section,
            $"flavor \"{key}\"");
        if (string.IsNullOrEmpty(options.TextTreeRendererKey))
        {
            throw new ComponentFactoryException(
                $"Missing option TextTreeRendererKey for flavor \"{key}\"");
        }

        GveRenderingPipeline pipeline = new(
            GetTextTreeRenderer(options.TextTreeRendererKey))
        {
            OperationIdPrefix = options.OperationIdPrefix ?? "",
            IncludeOperationCode = options.IncludeOperationCode
        };
        if (!string.IsNullOrEmpty(options.DocumentTemplateKey))
        {
            string template = GetDocumentTemplate(options.DocumentTemplateKey);
            try
            {
                pipeline.DocumentTemplate = template;
            }
            catch (Exception ex) when (ex is XmlException or ArgumentException)
            {
                throw new ComponentFactoryException("Invalid template " +
                    $"\"{options.DocumentTemplateKey}\": {ex.Message}", ex);
            }
        }
        pipeline.TreeBuilder.Configure(options.TreeBuilder ?? new());

        foreach (string k in options.FeatureMappingKeys ?? [])
            pipeline.FeatureMappings.Add(GetFeatureMapping(k));
        bool hasText = pipeline.FeatureMappings.Any(
            m => m.Target == GveFeatureTarget.Text);

        foreach (string k in options.TextTreeFilterKeys ?? [])
            pipeline.TextTreeFilters.Add(GetTextTreeFilter(k, hasText));
        foreach (string k in options.TextFilterKeys ?? [])
        {
            pipeline.TextFilters.Add(
                GetKeyedComponent<ITextFilter>("TextFilters", k, out _));
        }

        return pipeline;
    }

    /// <summary>
    /// Releases the host used by this factory.
    /// </summary>
    public void Dispose() => Host.Dispose();
}

/// <summary>
/// The options for a flavor in the configuration of
/// <see cref="GveRenderingFactory"/>.
/// </summary>
public class GveFlavorOptions
{
    /// <summary>
    /// Gets or sets the options for the tree builder.
    /// </summary>
    public GveTextTreeBuilderOptions? TreeBuilder { get; set; }

    /// <summary>
    /// Gets or sets the keys of the tree filters, in the order they must be
    /// applied.
    /// </summary>
    public IList<string>? TextTreeFilterKeys { get; set; }

    /// <summary>
    /// Gets or sets the key of the composite renderer arranging versions.
    /// </summary>
    public string? TextTreeRendererKey { get; set; }

    /// <summary>
    /// Gets or sets the prefix added to the ID of an operation to build its
    /// XML ID.
    /// </summary>
    public string? OperationIdPrefix { get; set; } =
        GveOperationListRenderer.DEFAULT_ID_PREFIX;

    /// <summary>
    /// Gets or sets a value indicating whether the list of operations includes
    /// their text.
    /// </summary>
    public bool IncludeOperationCode { get; set; } = true;

    /// <summary>
    /// Gets or sets the keys of the feature mappings, in the order features
    /// must be rendered.
    /// </summary>
    public IList<string>? FeatureMappingKeys { get; set; }

    /// <summary>
    /// Gets or sets the key of the document template. When not set, the
    /// pipeline just outputs the versions.
    /// </summary>
    public string? DocumentTemplateKey { get; set; }

    /// <summary>
    /// Gets or sets the keys of the text filters, in the order they must be
    /// applied.
    /// </summary>
    public IList<string>? TextFilterKeys { get; set; }
}

using Gve.Demo.Client.Services;
using Gve.Text;
using Microsoft.AspNetCore.Components;

namespace Gve.Demo.Client.Components;

/// <summary>
/// The features of all the nodes in a version.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class OpFeatureDictionaryView
{
    private string _filter = "";
    private bool _showTrace;

    /// <summary>
    /// Gets or sets the result with features.
    /// </summary>
    [Parameter, EditorRequired]
    public SnapshotResult? Result { get; set; }

    /// <summary>
    /// Gets or sets the version whose features are displayed.
    /// </summary>
    [Parameter, EditorRequired]
    public SnapshotVersion? Version { get; set; }

    /// <summary>
    /// Occurs when a node is selected.
    /// </summary>
    [Parameter]
    public EventCallback<int> NodeSelected { get; set; }

    /// <summary>
    /// Determines whether the specified feature was automatically added by
    /// operations rather than being specified by users.
    /// </summary>
    /// <param name="feature">The feature.</param>
    /// <returns>True if system feature.</returns>
    /// <exception cref="ArgumentNullException">feature</exception>
    public static bool IsSystemFeature(OperationFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return feature.IsTraceFeature() ||
            feature.Name == OperationMetadata.OPID_KEY ||
            feature.Name == OperationMetadata.DEL_KEY;
    }

    private bool IsMatch(OperationFeature feature) =>
        (_showTrace || !IsSystemFeature(feature)) &&
        (_filter.Length == 0 ||
         feature.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
         feature.Value?.Contains(_filter,
            StringComparison.OrdinalIgnoreCase) == true);

    private List<(ChainNode<char>, List<OperationFeature>)> GetGroups()
    {
        List<(ChainNode<char>, List<OperationFeature>)> groups = [];
        if (Result == null || Version == null) return groups;

        // nodes in text order, followed by those no more in the text
        foreach (ChainNode<char> node in Version.Nodes.Concat(
            Result.Context.Chain.Nodes.Where(
                n => !Version.NodeIds.Contains(n.Id))))
        {
            List<OperationFeature> features =
                [.. Result.GetNodeFeatures(Version.Tag, node.Id)
                    .Where(IsMatch)];
            if (features.Count > 0) groups.Add((node, features));
        }
        return groups;
    }
}

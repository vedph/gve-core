using Gve.Demo.Client.Services;
using Gve.Text;
using Microsoft.AspNetCore.Components;

namespace Gve.Demo.Client.Components;

/// <summary>
/// Details about a chain node: the versions it belongs to, its links, the
/// operations which refer to it, and its features.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class NodeInspector
{
    private ChainNode<char>? _node;
    private string _versions = "";
    private List<ChainEdge> _incoming = [];
    private List<ChainEdge> _outgoing = [];
    private List<SnapshotStep> _steps = [];
    private IReadOnlyList<OperationFeature> _features = [];

    /// <summary>
    /// Gets or sets the result including the node.
    /// </summary>
    [Parameter, EditorRequired]
    public SnapshotResult? Result { get; set; }

    /// <summary>
    /// Gets or sets the ID of the node to inspect.
    /// </summary>
    [Parameter]
    public int? NodeId { get; set; }

    /// <summary>
    /// Occurs when another node, or no node, is selected.
    /// </summary>
    [Parameter]
    public EventCallback<int?> NodeIdChanged { get; set; }

    /// <summary>
    /// Gets or sets the tag of the version whose features are displayed.
    /// </summary>
    [Parameter]
    public string? ActiveTag { get; set; }

    /// <summary>
    /// Occurs when a version is selected.
    /// </summary>
    [Parameter]
    public EventCallback<string> TagSelected { get; set; }

    /// <summary>
    /// Called when parameters are set.
    /// </summary>
    protected override void OnParametersSet()
    {
        _node = NodeId == null ? null : Result?.GetNode(NodeId.Value);
        if (_node == null || Result == null) return;

        int id = _node.Id;
        _versions = Result.GetTagRanges(Result.Versions
            .Where(v => v.NodeIds.Contains(id)).Select(v => v.Tag));
        _incoming = [.. Result.Edges.Where(e => e.TargetId == id)];
        _outgoing = [.. Result.Edges.Where(e => e.SourceId == id)];
        _steps = [.. Result.Steps.Where(s =>
            s.Step.RefNodeIds.Contains(id) ||
            s.OutputTag == _node.SourceTag)];
        _features = ActiveTag != null
            ? Result.GetNodeFeatures(ActiveTag, id) : [];
    }

    private RenderFragment NodeLink(int id, string terminal) => builder =>
    {
        ChainNode<char>? node = Result?.GetNode(id);
        if (node == null)
        {
            builder.AddContent(0, terminal);
            return;
        }
        builder.OpenElement(1, "button");
        builder.AddAttribute(2, "type", "button");
        builder.AddAttribute(3, "onclick", EventCallback.Factory.Create(
            this, () => NodeIdChanged.InvokeAsync(id)));
        builder.AddContent(4, $"{CharLabel.Get(node.Data)} #{id}");
        builder.CloseElement();
    };
}

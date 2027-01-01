using Gve.Demo.Client.Services;
using Gve.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Globalization;

namespace Gve.Demo.Client.Components;

/// <summary>
/// Chain view component. This component draws the nodes and links of a chain
/// as an SVG diagram. Panning, zooming and dragging happen in the browser
/// (see <c>ChainView.razor.js</c>), without any server roundtrip.
/// </summary>
/// <seealso cref="ComponentBase" />
public sealed partial class ChainView
{
    private SnapshotResult? _result;
    private ChainLayout? _layout;
    private ElementReference _svg;
    private ElementReference _zoomLabel;
    private IJSObjectReference? _module;
    private IJSObjectReference? _view;
    private DotNetObjectReference<ChainView>? _self;
    private HashSet<string> _shownTags = [];
    private HashSet<int> _removedIds = [];
    private bool _mergeRuns = true;
    private bool _showLabels = true;
    private bool _moved;
    private bool _resetPending;
    private bool _wasVisible;
    private int _rowWidth = 1000;
    private int? _focusedNodeId;

    [Inject]
    private IJSRuntime JSRuntime { get; set; } = null!;

    /// <summary>
    /// Gets or sets the result whose chain must be displayed.
    /// </summary>
    [Parameter, EditorRequired]
    public SnapshotResult? Result { get; set; }

    /// <summary>
    /// Gets or sets the tag of the version to highlight, if any.
    /// </summary>
    [Parameter]
    public string? ActiveTag { get; set; }

    /// <summary>
    /// Gets or sets the ID of the selected node, if any.
    /// </summary>
    [Parameter]
    public int? SelectedNodeId { get; set; }

    /// <summary>
    /// Occurs when the selected node ID has changed.
    /// </summary>
    [Parameter]
    public EventCallback<int?> SelectedNodeIdChanged { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this view is visible. The
    /// initial zoom can be calculated only once it is.
    /// </summary>
    [Parameter]
    public bool Visible { get; set; } = true;

    private SnapshotVersion? Active => Result?.GetVersion(ActiveTag);

    private IEnumerable<string> AllTags =>
        Result?.Versions.Select(v => v.Tag) ?? [];

    /// <summary>
    /// Called when parameters are set.
    /// </summary>
    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(_result, Result))
        {
            _result = Result;
            _shownTags = [.. AllTags];
            _focusedNodeId = null;
            BuildLayout();
        }
        _removedIds = [.. Active?.DeletedNodes.Select(n => n.Id) ?? []];
    }

    /// <summary>
    /// Called after rendering.
    /// </summary>
    /// <param name="firstRender">True if first render.</param>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            if (firstRender)
            {
                _self = DotNetObjectReference.Create(this);
                _module = await JSRuntime.InvokeAsync<IJSObjectReference>(
                    "import",
                    "./Components/ChainView.razor.js");
                _view = await _module.InvokeAsync<IJSObjectReference>(
                    "create", _svg, _zoomLabel, _self);
            }
            if (_view == null || !Visible)
            {
                _wasVisible = false;
                return;
            }

            if (_resetPending)
            {
                _resetPending = false;
                await _view.InvokeVoidAsync("home");
            }

            // show the node when selected from outside
            if (SelectedNodeId != _focusedNodeId || !_wasVisible)
            {
                _wasVisible = true;
                _focusedNodeId = SelectedNodeId;
                if (SelectedNodeId != null &&
                    _layout?.GetUnit(SelectedNodeId.Value) is LayoutUnit u)
                {
                    await _view.InvokeVoidAsync("reveal", u.Key);
                }
            }
        }
        catch (JSDisconnectedException)
        {
            // the page was closed
        }
    }

    private async Task CallViewAsync(string name, params object[] args)
    {
        try
        {
            if (_view != null) await _view.InvokeVoidAsync(name, args);
        }
        catch (JSDisconnectedException)
        {
            // the page was closed
        }
    }

    private void BuildLayout()
    {
        _moved = false;
        _resetPending = true;
        _layout = Result == null ? null : new ChainLayout(Result, _shownTags,
            new ChainLayoutOptions(_mergeRuns, _rowWidth));
    }

    private void SetMergeRuns(bool value)
    {
        _mergeRuns = value;
        BuildLayout();
    }

    private void SetRowWidth(ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), out int width)) return;
        _rowWidth = width;
        BuildLayout();
    }

    private void SetShownTags(IEnumerable<string>? tags)
    {
        _shownTags = [.. tags ?? []];
        BuildLayout();
    }

    private void ResetLayout() => BuildLayout();

    private Task SelectAsync(ChainNode<char>? node)
    {
        if (node == null) return Task.CompletedTask;
        int? id = node.Id == SelectedNodeId ? null : node.Id;
        // no need to reveal a node which was clicked
        _focusedNodeId = id;
        return SelectedNodeIdChanged.InvokeAsync(id);
    }

    /// <summary>
    /// Called by the browser when a unit was dragged.
    /// </summary>
    /// <param name="key">The unit key.</param>
    /// <param name="dx">The X offset.</param>
    /// <param name="dy">The Y offset.</param>
    [JSInvokable]
    public void OnUnitMoved(string key, double dx, double dy)
    {
        _layout?.Move(key, dx, dy);
        _moved = true;
        StateHasChanged();
    }

    private static string N(double n) =>
        n.ToString("0.#", CultureInfo.InvariantCulture);

    #region Edges
    private bool IsActive(LayoutEdge edge) =>
        ActiveTag != null && edge.Data.PathTags.Contains(ActiveTag);

    private string GetEdgeClass(LayoutEdge edge)
    {
        string css = "edge";
        if (Active != null)
        {
            css += IsActive(edge) ? " on" : " off";
            // new links are those which were not in the input version
            if (IsActive(edge) && Active.Step != null &&
                !edge.Data.Tags.Contains(Active.Step.InputTag))
            {
                css += " is-new";
            }
        }
        if (edge.IsShared) css += " shared";
        if (edge.Data.PathTags.Count == 0) css += " off-path";
        return css;
    }

    private string GetEdgeStyle(LayoutEdge edge)
    {
        string? color = IsActive(edge)
            ? Active?.Color
            : edge.IsShared
                ? null
                : Result?.GetVersion(edge.Data.Tags[0])?.Color;
        return color == null ? "" : $"--c: {color}";
    }

    private string GetEdgeLabel(LayoutEdge edge)
    {
        string label = Result!.GetTagRanges(edge.Data.Tags);
        return label.Length > 12 ? edge.Data.Tags[0] + "\u2026" : label;
    }

    private string GetNodeTitle(int id, string terminal) =>
        Result?.GetNode(id) is ChainNode<char> n
            ? $"{CharLabel.Get(n.Data)} #{n.Id}" : terminal;

    private string GetEdgeTitle(LayoutEdge edge) =>
        $"{GetNodeTitle(edge.Data.SourceId, "start")} \u2192 " +
        $"{GetNodeTitle(edge.Data.TargetId, "end")}\n" +
        $"versions: {Result!.GetTagRanges(edge.Data.Tags)}" +
        (edge.Data.PathTags.Count == 0
            ? "\nnot used by the text of any version shown" : "");
    #endregion

    #region Units
    private string GetUnitClass(LayoutUnit unit)
    {
        if (unit.IsTerminal) return "unit terminal";
        string css = "unit";
        if (Active != null)
        {
            ChainNode<char> node = unit.Nodes[0];
            if (Active.NodeIds.Contains(node.Id))
            {
                css += " in";
                if (node.SourceTag == ActiveTag && Active.Step != null)
                    css += " is-new";
            }
            else
            {
                css += _removedIds.Contains(node.Id) ? " gone" : " out";
            }
        }
        if (unit.Nodes.Any(n => n.Id == SelectedNodeId)) css += " selected";
        return css;
    }

    private string GetCharClass(ChainNode<char> node, bool wide) =>
        "char" + (wide ? " code" : "") +
        (node.Id == SelectedNodeId ? " chosen" : "") +
        (char.IsWhiteSpace(node.Data) ? " space" : "");

    private bool HasFeatures(ChainNode<char> node) =>
        ActiveTag != null && Result!.GetNodeFeatures(ActiveTag, node.Id)
            .Any(f => !OpFeatureDictionaryView.IsSystemFeature(f));

    private string GetUnitTitle(LayoutUnit unit)
    {
        if (unit.IsTerminal) return unit.Key == "head" ? "start" : "end";
        int id = unit.Nodes[0].Id;
        string versions = Result!.GetTagRanges(Result.Versions
            .Where(v => v.NodeIds.Contains(id)).Select(v => v.Tag));
        return $"#{unit.IdLabel}\nadded by: {unit.Nodes[0].SourceTag}\n" +
            $"in versions: {(versions.Length > 0 ? versions : "-")}";
    }
    #endregion

    /// <summary>
    /// Releases the browser resources.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_view != null)
            {
                await _view.InvokeVoidAsync("dispose");
                await _view.DisposeAsync();
            }
            if (_module != null) await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // the page was closed
        }
        _self?.Dispose();
    }
}

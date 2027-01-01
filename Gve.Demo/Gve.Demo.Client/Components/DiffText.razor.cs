using Gve.Demo.Client.Services;
using Gve.Text;
using Microsoft.AspNetCore.Components;

namespace Gve.Demo.Client.Components;

/// <summary>
/// The text of a version, displayed with its differences from another one.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class DiffText
{
    private IReadOnlyList<DiffSegment> _segments = [];
    private bool _isUnchanged;
    private bool _dirty = true;

    /// <summary>
    /// Gets or sets the nodes of the version to compare with. When null,
    /// the text is displayed without any comparison.
    /// </summary>
    [Parameter]
    public IReadOnlyList<ChainNode<char>>? OldNodes { get; set; }

    /// <summary>
    /// Gets or sets the nodes of the displayed version.
    /// </summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<ChainNode<char>> Nodes { get; set; } = [];

    /// <summary>
    /// Gets or sets the IDs of nodes to mark, like the annotated ones.
    /// </summary>
    [Parameter]
    public IEnumerable<int>? MarkedIds { get; set; }

    /// <summary>
    /// Sets the parameters, comparing versions only when they changed.
    /// </summary>
    /// <param name="parameters">The parameters.</param>
    public override Task SetParametersAsync(ParameterView parameters)
    {
        IReadOnlyList<ChainNode<char>>? oldNodes = OldNodes;
        IReadOnlyList<ChainNode<char>> nodes = Nodes;
        IEnumerable<int>? ids = MarkedIds;

        parameters.SetParameterProperties(this);

        if (_dirty || !ReferenceEquals(oldNodes, OldNodes) ||
            !ReferenceEquals(nodes, Nodes) || !ReferenceEquals(ids, MarkedIds))
        {
            _segments = ChainDiffer.Compare(OldNodes ?? Nodes, Nodes,
                MarkedIds?.ToHashSet());
            _isUnchanged = OldNodes != null &&
                _segments.All(s => s.Kind == DiffKind.Equal);
            _dirty = true;
        }
        return base.SetParametersAsync(ParameterView.Empty);
    }

    /// <summary>
    /// Renders only when the comparison has changed.
    /// </summary>
    protected override bool ShouldRender() => _dirty;

    /// <summary>
    /// Called after rendering.
    /// </summary>
    /// <param name="firstRender">True if first render.</param>
    protected override void OnAfterRender(bool firstRender) => _dirty = false;

    private static string? GetClass(DiffSegment segment)
    {
        string css = (segment.IsMoved ? "moved " : "") +
            (segment.IsReferenced ? "marked" : "");
        return css.Length > 0 ? css : null;
    }

    private static string GetTitle(DiffSegment segment)
    {
        string action = segment.Kind == DiffKind.Added
            ? (segment.IsMoved ? "moved here" : "added")
            : (segment.IsMoved ? "moved away" : "removed");
        return $"{action}: " + string.Join(" ",
            segment.Nodes.Take(20).Select(n => $"#{n.Id}")) +
            (segment.Nodes.Count > 20 ? "\u2026" : "");
    }

    private static string GetText(DiffSegment segment) =>
        CharLabel.GetText([.. segment.Nodes.Select(n => n.Data)],
            segment.Kind != DiffKind.Equal);
}

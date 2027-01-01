using Gve.Demo.Client.Services;
using Microsoft.AspNetCore.Components;

namespace Gve.Demo.Client.Components;

/// <summary>
/// List of characters with their node IDs.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class StringView
{
    private IList<CharModel>? _renderedChars;
    private int? _renderedId;

    /// <summary>
    /// Gets or sets the characters.
    /// </summary>
    [Parameter]
    public IList<CharModel> Chars { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether these characters were deleted.
    /// </summary>
    [Parameter]
    public bool Deleted { get; set; }

    /// <summary>
    /// Gets or sets the ID of the selected character.
    /// </summary>
    [Parameter]
    public int? SelectedId { get; set; }

    /// <summary>
    /// Occurs when a character is selected.
    /// </summary>
    [Parameter]
    public EventCallback<CharModel> CharSelected { get; set; }

    /// <summary>
    /// Avoids rendering again hundreds of characters when nothing changed.
    /// </summary>
    protected override bool ShouldRender() =>
        !ReferenceEquals(_renderedChars, Chars) || _renderedId != SelectedId;

    /// <summary>
    /// Called after rendering.
    /// </summary>
    /// <param name="firstRender">True if first render.</param>
    protected override void OnAfterRender(bool firstRender)
    {
        _renderedChars = Chars;
        _renderedId = SelectedId;
    }

    private string GetTitle(CharModel c) => Deleted
        ? $"ID {c.Id} (deleted)" : $"ID {c.Id}, index {c.Index}";
}

/// <summary>
/// A character in <see cref="StringView"/>.
/// </summary>
/// <param name="Id">The node ID.</param>
/// <param name="Index">The index in the text.</param>
/// <param name="Value">The character.</param>
public sealed record CharModel(int Id, int Index, char Value)
{
    /// <summary>
    /// Gets the visible label for this character.
    /// </summary>
    public string Label { get; } = CharLabel.Get(Value);

    /// <summary>
    /// Converts to string.
    /// </summary>
    /// <returns>String.</returns>
    public override string ToString() => $"#{Id} [{Index}] {Label}";
}

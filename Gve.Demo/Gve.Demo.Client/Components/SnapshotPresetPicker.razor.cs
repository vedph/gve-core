using Gve.Demo.Client.Services;
using Microsoft.AspNetCore.Components;

namespace Gve.Demo.Client.Components;

/// <summary>
/// Picker for the preset texts and operations.
/// </summary>
/// <seealso cref="ComponentBase" />
public partial class SnapshotPresetPicker
{
    /// <summary>
    /// Gets or sets the presets.
    /// </summary>
    [Parameter]
    public List<SnapshotPreset> Presets { get; set; }

    /// <summary>
    /// Gets or sets the selected preset.
    /// </summary>
    public SnapshotPreset? SelectedPreset { get; set; }

    /// <summary>
    /// Occurs when a preset is selected.
    /// </summary>
    [Parameter]
    public EventCallback<SnapshotPreset> OnPresetSelected { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether picking is disabled.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SnapshotPresetPicker"/>
    /// class.
    /// </summary>
    public SnapshotPresetPicker()
    {
        Presets = SnapshotPresetLoader.Load();
    }

    private async Task PickPresetAsync(SnapshotPreset? preset)
    {
        SelectedPreset = preset;
        if (preset != null) await OnPresetSelected.InvokeAsync(preset);
    }
}

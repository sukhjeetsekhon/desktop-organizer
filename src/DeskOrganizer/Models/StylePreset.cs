namespace DeskOrganizer.Models;

/// <summary>
/// Named reusable style preset that can be applied to any panel.
/// </summary>
public sealed class StylePreset
{
    public string Name { get; set; } = "Default";
    public PanelStyleConfig Style { get; set; } = new();
}

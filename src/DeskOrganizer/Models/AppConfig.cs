namespace DeskOrganizer.Models;

/// <summary>
/// Root application configuration persisted to JSON.
/// </summary>
public sealed class AppConfig
{
    public bool RunOnStartup { get; set; } = true;
    public bool PortableMode { get; set; } = false;
    public bool DoubleClickDesktopToToggle { get; set; } = true;
    public bool MagneticSnapping { get; set; } = true;
    public double SnapThreshold { get; set; } = 10.0;
    public string PeekHotkey { get; set; } = "Win+Space";
    public string ToggleAllHotkey { get; set; } = "Ctrl+Alt+D";
    public int ActivePageIndex { get; set; } = 0;
    public bool PanelsHidden { get; set; } = false;

    public List<PanelConfig> Panels { get; set; } = [];
    public List<StylePreset> Presets { get; set; } = [];
}

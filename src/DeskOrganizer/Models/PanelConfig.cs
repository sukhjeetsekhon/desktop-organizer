namespace DeskOrganizer.Models;

public enum SubfolderNavMode
{
    NavigateInTab,
    OpenInExplorer
}

/// <summary>
/// Configuration for a single desktop organizer panel.
/// </summary>
public sealed class PanelConfig
{
    public string PanelId { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Desktop";

    // Window bounds (DIPs)
    public double X { get; set; } = 80;
    public double Y { get; set; } = 80;
    public double Width { get; set; } = 420;
    public double Height { get; set; } = 360;

    // Desktop Pages & Virtual Desktops
    public int PageIndex { get; set; } = 0;
    public string? VirtualDesktopId { get; set; } // null = show on all virtual desktops

    // Behavior
    public bool IsLocked { get; set; } = false;
    public bool IsRolledUp { get; set; } = false;
    public bool RollUpOnHover { get; set; } = false;
    public bool BringToFront { get; set; } = false;
    public bool KeepForwardHistoryAtRoot { get; set; } = false;
    public bool ShowFilePreview { get; set; } = true;
    public SubfolderNavMode SubfolderNavMode { get; set; } = SubfolderNavMode.NavigateInTab;

    // Tabs & Active Tab
    public int ActiveTabIndex { get; set; } = 0;
    public List<TabConfig> Tabs { get; set; } = [];

    // Visual Style
    public PanelStyleConfig Style { get; set; } = new();
}

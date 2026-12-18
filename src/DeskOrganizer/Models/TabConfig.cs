namespace DeskOrganizer.Models;

public enum TabType
{
    FolderPortal,
    VirtualGroup
}

public enum TabSortMode
{
    None,
    NameAsc,
    NameDesc,
    DateCreated,
    DateModified,
    Size,
    FileType
}

public sealed class ItemPosition
{
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>
/// Represents a single tab within a desktop panel.
/// </summary>
public sealed class TabConfig
{
    public string TabId { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New Tab";
    public TabType TabType { get; set; } = TabType.FolderPortal;
    public TabSortMode SortMode { get; set; } = TabSortMode.None;
    public string FolderPath { get; set; } = string.Empty;
    public List<FrameItem> Items { get; set; } = [];
    public Dictionary<string, List<string>> CustomFolderOrders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ItemPosition> FreeformPositions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

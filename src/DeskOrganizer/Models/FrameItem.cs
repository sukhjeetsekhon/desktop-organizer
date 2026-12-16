namespace DeskOrganizer.Models;

/// <summary>
/// Represents a single file, folder, or URL shortcut item inside a panel tab.
/// </summary>
public sealed class FrameItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsFolder { get; set; }
}

using System.IO;
using System.Text.RegularExpressions;
using DeskOrganizer.Models;

namespace DeskOrganizer.Services;

public sealed class WpfSearchResult
{
    public required FrameItem Item { get; init; }
    public string? Subtitle { get; init; }
}

public sealed class WpfSearchService
{
    public Task<List<WpfSearchResult>> SearchAsync(PanelConfig panel, int activeTabIndex, string query, bool allTabs, bool useRegex, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var results = new List<WpfSearchResult>();
            if (string.IsNullOrWhiteSpace(query) || panel.Tabs.Count == 0) return results;

            Func<string, bool> match = s => s.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (useRegex)
            {
                try { var rx = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled); match = s => rx.IsMatch(s); }
                catch { }
            }

            var tabs = allTabs ? panel.Tabs : [panel.Tabs[Math.Clamp(activeTabIndex, 0, panel.Tabs.Count - 1)]];
            var showHidden = panel.Style.ShowHiddenFiles;
            var showExt = panel.Style.ShowFileExtensions;

            foreach (var tab in tabs)
            {
                if (ct.IsCancellationRequested || results.Count >= 400) break;
                if (tab.TabType == TabType.VirtualGroup)
                {
                    foreach (var it in tab.Items)
                    {
                        if (match(it.DisplayName) || match(it.Path))
                            results.Add(new WpfSearchResult { Item = it, Subtitle = allTabs ? tab.Title : null });
                    }
                    continue;
                }

                if (string.IsNullOrWhiteSpace(tab.FolderPath) || !Directory.Exists(tab.FolderPath)) continue;
                var opts = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 10,
                    IgnoreInaccessible = true,
                    AttributesToSkip = showHidden ? FileAttributes.None : FileAttributes.Hidden | FileAttributes.System
                };

                try
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(tab.FolderPath, "*", opts))
                    {
                        if (ct.IsCancellationRequested || results.Count >= 400) break;
                        var fn = Path.GetFileName(entry);
                        if (!match(fn)) continue;
                        bool isDir;
                        try { isDir = (File.GetAttributes(entry) & FileAttributes.Directory) != 0; } catch { continue; }
                        var disp = isDir || showExt ? fn : Path.GetFileNameWithoutExtension(entry);
                        var relDir = Path.GetDirectoryName(Path.GetRelativePath(tab.FolderPath, entry));
                        var sub = allTabs && !string.IsNullOrEmpty(relDir) && relDir != "." ? $"{tab.Title}\\{relDir}"
                            : allTabs ? tab.Title
                            : !string.IsNullOrEmpty(relDir) && relDir != "." ? relDir : null;
                        results.Add(new WpfSearchResult
                        {
                            Item = new FrameItem { Path = entry, DisplayName = string.IsNullOrEmpty(disp) ? fn : disp, IsFolder = isDir },
                            Subtitle = sub
                        });
                    }
                }
                catch { }
            }
            return results;
        }, ct);
    }
}

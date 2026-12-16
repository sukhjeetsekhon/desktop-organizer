using System.Text.RegularExpressions;
using DeskOrganizer.Models;
using DeskOrganizer.ViewModels;

namespace DeskOrganizer.Services;

/// <summary>
/// Performs async, cancellable search across a panel's active tab (including subfolders)
/// or all tabs in the panel, with optional regex matching.
/// </summary>
public sealed class SearchService
{
    private const int MaxResults = 400;

    public Task<List<FrameItemViewModel>> SearchAsync(
        PanelConfig panel,
        int activeTabIndex,
        string query,
        bool searchAllTabs,
        bool useRegex,
        CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var results = new List<FrameItemViewModel>();
            if (string.IsNullOrWhiteSpace(query) || panel.Tabs.Count == 0)
            {
                return results;
            }

            Func<string, bool> matcher = CreateMatcher(query, useRegex);
            var targetTabs = searchAllTabs
                ? panel.Tabs
                : [panel.Tabs[Math.Clamp(activeTabIndex, 0, panel.Tabs.Count - 1)]];

            var showHidden = panel.Style.ShowHiddenFiles;
            var showExt = panel.Style.ShowFileExtensions;

            foreach (var tab in targetTabs)
            {
                if (ct.IsCancellationRequested || results.Count >= MaxResults) break;

                if (tab.TabType == TabType.VirtualGroup)
                {
                    foreach (var item in tab.Items)
                    {
                        if (ct.IsCancellationRequested || results.Count >= MaxResults) break;
                        if (matcher(item.DisplayName) || matcher(item.Path))
                        {
                            results.Add(new FrameItemViewModel(item, searchAllTabs ? tab.Title : null)
                            {
                                IconSize = panel.Style.IconSize,
                                FontSize = panel.Style.FontSize,
                                LabelColorHex = panel.Style.LabelColor
                            });
                        }
                    }
                    continue;
                }

                if (string.IsNullOrWhiteSpace(tab.FolderPath) || !Directory.Exists(tab.FolderPath))
                {
                    continue;
                }

                var enumOptions = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = showHidden
                        ? FileAttributes.ReparsePoint
                        : FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
                };

                try
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(tab.FolderPath, "*", enumOptions))
                    {
                        if (ct.IsCancellationRequested || results.Count >= MaxResults) break;

                        var fileName = Path.GetFileName(entry);
                        if (!matcher(fileName)) continue;

                        bool isDir;
                        try
                        {
                            isDir = (File.GetAttributes(entry) & FileAttributes.Directory) != 0;
                        }
                        catch
                        {
                            continue;
                        }

                        var displayName = isDir || showExt
                            ? fileName
                            : Path.GetFileNameWithoutExtension(entry);

                        var rel = Path.GetRelativePath(tab.FolderPath, entry);
                        var relDir = Path.GetDirectoryName(rel);
                        string? subtitle = null;
                        if (searchAllTabs && !string.IsNullOrEmpty(relDir) && relDir != ".")
                            subtitle = $"{tab.Title}\\{relDir}";
                        else if (searchAllTabs)
                            subtitle = tab.Title;
                        else if (!string.IsNullOrEmpty(relDir) && relDir != ".")
                            subtitle = relDir;

                        results.Add(new FrameItemViewModel(
                            new FrameItem
                            {
                                Path = entry,
                                DisplayName = string.IsNullOrEmpty(displayName) ? fileName : displayName,
                                IsFolder = isDir
                            },
                            subtitle)
                        {
                            IconSize = panel.Style.IconSize,
                            FontSize = panel.Style.FontSize,
                            LabelColorHex = panel.Style.LabelColor
                        });
                    }
                }
                catch
                {
                    // Ignore enumeration errors
                }
            }

            return results;
        }, ct);
    }

    private static Func<string, bool> CreateMatcher(string query, bool useRegex)
    {
        if (useRegex)
        {
            try
            {
                var regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled);
                return s => regex.IsMatch(s);
            }
            catch
            {
                // Fallback to literal substring if regex syntax is incomplete while typing
            }
        }

        return s => s.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using DeskOrganizer.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using WinUIInput = Microsoft.UI.Input.InputKeyboardSource;

namespace DeskOrganizer.Services;

/// <summary>
/// Handles file/folder drop operations into Folder Portals and Virtual Groups
/// with standard Windows Explorer move/copy/shortcut semantics, plus reverse drag-out.
/// </summary>
public sealed class DragDropService
{
    public static DataPackageOperation GetRequestedFolderOperation(DataPackageOperation allowed)
    {
        var ctrl = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);
        var alt = IsKeyDown(VirtualKey.Menu);

        if (alt && allowed.HasFlag(DataPackageOperation.Link))
            return DataPackageOperation.Link;
        if (ctrl && allowed.HasFlag(DataPackageOperation.Copy))
            return DataPackageOperation.Copy;
        if (shift && allowed.HasFlag(DataPackageOperation.Move))
            return DataPackageOperation.Move;

        return allowed.HasFlag(DataPackageOperation.Move)
            ? DataPackageOperation.Move
            : DataPackageOperation.Copy;
    }

    public async Task<bool> DropIntoTabAsync(TabConfig tab, string? targetFolderOverride, IReadOnlyList<IStorageItem> items)
    {
        if (items.Count == 0) return false;

        if (tab.TabType == TabType.VirtualGroup)
        {
            var added = false;
            var nextOrder = tab.Items.Count > 0 ? tab.Items.Max(x => x.SortOrder) + 1 : 0;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Path)) continue;
                if (tab.Items.Any(x => string.Equals(x.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var isDir = item.IsOfType(StorageItemTypes.Folder);
                tab.Items.Add(new FrameItem
                {
                    Path = item.Path,
                    DisplayName = item.Name,
                    IsFolder = isDir,
                    SortOrder = nextOrder++
                });
                added = true;
            }
            return added;
        }

        var destDir = !string.IsNullOrWhiteSpace(targetFolderOverride) && Directory.Exists(targetFolderOverride)
            ? targetFolderOverride
            : tab.FolderPath;

        if (string.IsNullOrWhiteSpace(destDir) || !Directory.Exists(destDir))
            return false;

        var ctrl = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);
        var alt = IsKeyDown(VirtualKey.Menu);

        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                var srcPath = item.Path;
                if (string.IsNullOrWhiteSpace(srcPath)) continue;

                var srcParent = Path.GetDirectoryName(srcPath);
                if (string.Equals(srcParent, destDir, StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = Path.GetFileName(srcPath);
                var destPath = Path.Combine(destDir, name);

                if (alt)
                {
                    CreateShortcut(Path.Combine(destDir, Path.GetFileNameWithoutExtension(name) + ".lnk"), srcPath);
                    continue;
                }

                var sameRoot = string.Equals(
                    Path.GetPathRoot(srcPath),
                    Path.GetPathRoot(destDir),
                    StringComparison.OrdinalIgnoreCase);

                var shouldMove = shift || (!ctrl && sameRoot);

                try
                {
                    if (item.IsOfType(StorageItemTypes.Folder))
                    {
                        destPath = EnsureUniquePath(destPath, isDirectory: true);
                        if (shouldMove)
                        {
                            Directory.Move(srcPath, destPath);
                        }
                        else
                        {
                            CopyDirectory(srcPath, destPath);
                        }
                    }
                    else
                    {
                        destPath = EnsureUniquePath(destPath, isDirectory: false);
                        if (shouldMove)
                        {
                            File.Move(srcPath, destPath);
                        }
                        else
                        {
                            File.Copy(srcPath, destPath, overwrite: false);
                        }
                    }
                }
                catch
                {
                    // Ignore locked/inaccessible files
                }
            }
        });

        return true;
    }

    public static async Task<List<IStorageItem>> ResolveStorageItemsAsync(IEnumerable<string> paths)
    {
        var list = new List<IStorageItem>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    list.Add(await StorageFolder.GetFolderFromPathAsync(path));
                }
                else if (File.Exists(path))
                {
                    list.Add(await StorageFile.GetFileFromPathAsync(path));
                }
            }
            catch
            {
                // Skip inaccessible items
            }
        }
        return list;
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        var state = WinUIInput.GetKeyStateForCurrentThread(key);
        return state.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
    }

    private static string EnsureUniquePath(string targetPath, bool isDirectory)
    {
        if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
            return targetPath;

        var dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
        var baseName = isDirectory ? Path.GetFileName(targetPath) : Path.GetFileNameWithoutExtension(targetPath);
        var ext = isDirectory ? string.Empty : Path.GetExtension(targetPath);

        for (var i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{baseName} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
        return targetPath;
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)));
        }
    }

    public static string? TryResolveShortcutTarget(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return null;

        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(path, 0);
            var sb = new System.Text.StringBuilder(260);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var target = sb.ToString();
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(targetPath);
            var workingDir = Directory.Exists(targetPath) ? targetPath : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(workingDir))
            {
                link.SetWorkingDirectory(workingDir);
            }
            ((IPersistFile)link).Save(EnsureUniquePath(shortcutPath, isDirectory: false), false);
        }
        catch
        {
            // Ignore shortcut creation failures
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}

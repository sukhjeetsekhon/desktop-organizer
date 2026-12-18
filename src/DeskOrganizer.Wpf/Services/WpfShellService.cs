using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskOrganizer.Models;

namespace DeskOrganizer.Services;

/// <summary>
/// WPF Windows Shell integration: crisp high-DPI icons/thumbnails (SHGetImageList / IShellItemImageFactory),
/// native IContextMenu right-click menus, .lnk resolution, and Explorer file drop operations.
/// </summary>
public sealed class WpfShellService
{
    private readonly record struct IconKey(string Path, int Size, long Ticks);
    private readonly ConcurrentDictionary<IconKey, BitmapSource> _iconCache = new();

    public BitmapSource? GetIcon(string path, int size)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        long ticks = 0;
        try
        {
            ticks = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks
                : Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path).Ticks : 0;
        }
        catch { }

        var key = new IconKey(path.ToLowerInvariant(), size, ticks);
        if (_iconCache.TryGetValue(key, out var cached)) return cached;

        var bmp = ExtractIcon(path, size);
        if (bmp is not null)
        {
            bmp.Freeze();
            _iconCache[key] = bmp;
        }
        return bmp;
    }

    private static BitmapSource? ExtractIcon(string path, int size)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var isMedia = ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp"
            or ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".pdf";

        if (!isMedia)
        {
            var fromList = ExtractViaImageList(path);
            if (fromList is not null) return fromList;
        }

        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0 || factory is null)
            return null;

        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            const int SIIGBF_RESIZETOFIT = 0x00;
            const int SIIGBF_BIGGERSIZEOK = 0x01;
            const int SIIGBF_ICONONLY = 0x04;
            const int SIIGBF_SCALEUP = 0x100;
            var flags = isMedia ? SIIGBF_RESIZETOFIT | SIIGBF_BIGGERSIZEOK : SIIGBF_RESIZETOFIT | SIIGBF_ICONONLY | SIIGBF_SCALEUP;
            var hr = factory.GetImage(new SIZE(size, size), flags, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero) return null;
            return HBitmapToBitmapSource(hBitmap);
        }
        catch { return null; }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    private static BitmapSource? ExtractViaImageList(string path)
    {
        const uint SHGFI_SYSICONINDEX = 0x00004000;
        var shfi = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_SYSICONINDEX) == IntPtr.Zero)
            return null;

        var jumbo = GetFromImageList(shfi.iIcon, 0x4); // SHIL_JUMBO 256x256
        if (jumbo is not null && !IsTopLeftPadded(jumbo)) return jumbo;
        return GetFromImageList(shfi.iIcon, 0x2) ?? jumbo; // SHIL_EXTRALARGE 48x48
    }

    private static BitmapSource? GetFromImageList(int iconIndex, int listType)
    {
        var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        if (SHGetImageList(listType, ref iid, out var list) != 0 || list is null) return null;

        IntPtr hIcon = IntPtr.Zero;
        try
        {
            if (list.GetIcon(iconIndex, 1, out hIcon) != 0 || hIcon == IntPtr.Zero) return null;
            if (!GetIconInfo(hIcon, out var info)) return null;
            try
            {
                return info.hbmColor != IntPtr.Zero ? HBitmapToBitmapSource(info.hbmColor) : null;
            }
            finally
            {
                if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
                if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
            }
        }
        catch { return null; }
        finally
        {
            if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
            Marshal.ReleaseComObject(list);
        }
    }

    private static bool IsTopLeftPadded(BitmapSource bmp)
    {
        var w = bmp.PixelWidth;
        var h = bmp.PixelHeight;
        if (w < 64 || h < 64) return false;
        var stride = w * 4;
        var buf = new byte[h * stride];
        bmp.CopyPixels(buf, stride, 0);
        for (var y = h / 2; y < h; y += 6)
            for (var x = w / 2; x < w; x += 6)
                if (buf[y * stride + x * 4 + 3] > 10) return false;
        return true;
    }

    private static BitmapSource? HBitmapToBitmapSource(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out var bmp) == 0) return null;
        var w = bmp.bmWidth;
        var h = Math.Abs(bmp.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            }
        };

        var pixels = new byte[w * h * 4];
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hBitmap, 0, (uint)h, pixels, ref bmi, 0) <= 0) return null;
            return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    public void ShowContextMenu(IntPtr ownerHwnd, string path, int screenX, int screenY)
    {
        IntPtr pidl = IntPtr.Zero, hMenu = IntPtr.Zero, pFolder = IntPtr.Zero, pMenu = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return;
            var iidFolder = typeof(IShellFolder).GUID;
            if (SHBindToParent(pidl, ref iidFolder, out pFolder, out var childPidl) != 0 || pFolder == IntPtr.Zero) return;
            var folder = (IShellFolder)Marshal.GetObjectForIUnknown(pFolder);
            var iidCtx = new Guid("000214e4-0000-0000-c000-000000000046");
            folder.GetUIObjectOf(ownerHwnd, 1, [childPidl], ref iidCtx, IntPtr.Zero, out pMenu);
            if (pMenu == IntPtr.Zero) return;
            var ctx = (IContextMenu)Marshal.GetObjectForIUnknown(pMenu);
            hMenu = CreatePopupMenu();
            ctx.QueryContextMenu(hMenu, 0, 1, 0x7FFF, 0x00000004);
            var cmd = TrackPopupMenuEx(hMenu, 0x0102, screenX, screenY, ownerHwnd, IntPtr.Zero);
            if (cmd > 0)
            {
                var ici = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                    fMask = 0x00004000,
                    hwnd = ownerHwnd,
                    lpVerb = new IntPtr(cmd - 1),
                    lpVerbW = new IntPtr(cmd - 1),
                    nShow = 1
                };
                ctx.InvokeCommand(ref ici);
            }
        }
        catch { }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            if (pMenu != IntPtr.Zero) Marshal.Release(pMenu);
            if (pFolder != IntPtr.Zero) Marshal.Release(pFolder);
            if (pidl != IntPtr.Zero) ILFree(pidl);
        }
    }

    public static string? TryResolveShortcutTarget(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(path, 0);
            var sb = new System.Text.StringBuilder(260);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var t = sb.ToString();
            return string.IsNullOrWhiteSpace(t) ? null : t;
        }
        catch { return null; }
    }

    public static bool DropPathsIntoTab(TabConfig tab, string? targetFolderOverride, IEnumerable<string> paths, bool copy, bool createShortcut)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0) return false;

        if (tab.TabType == TabType.VirtualGroup && string.IsNullOrWhiteSpace(targetFolderOverride))
        {
            var added = false;
            var next = tab.Items.Count > 0 ? tab.Items.Max(x => x.SortOrder) + 1 : 0;
            foreach (var p in list)
            {
                if (tab.Items.Any(x => string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
                tab.Items.Add(new FrameItem { Path = p, DisplayName = Path.GetFileName(p), IsFolder = Directory.Exists(p), SortOrder = next++ });
                added = true;
            }
            return added;
        }

        var destDir = !string.IsNullOrWhiteSpace(targetFolderOverride) && Directory.Exists(targetFolderOverride)
            ? targetFolderOverride : tab.FolderPath;
        if (string.IsNullOrWhiteSpace(destDir) || !Directory.Exists(destDir)) return false;

        foreach (var src in list)
        {
            if (string.Equals(Path.GetDirectoryName(src), destDir, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(src, destDir, StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileName(src);
            var dest = Path.Combine(destDir, name);
            try
            {
                if (createShortcut)
                {
                    var link = (IShellLinkW)new ShellLink();
                    link.SetPath(src);
                    ((IPersistFile)link).Save(EnsureUnique(Path.Combine(destDir, Path.GetFileNameWithoutExtension(name) + ".lnk"), false), false);
                }
                else if (Directory.Exists(src))
                {
                    dest = EnsureUnique(dest, true);
                    if (copy || !string.Equals(Path.GetPathRoot(src), Path.GetPathRoot(destDir), StringComparison.OrdinalIgnoreCase))
                        CopyDir(src, dest);
                    else Directory.Move(src, dest);
                }
                else if (File.Exists(src))
                {
                    dest = EnsureUnique(dest, false);
                    if (copy || !string.Equals(Path.GetPathRoot(src), Path.GetPathRoot(destDir), StringComparison.OrdinalIgnoreCase))
                        File.Copy(src, dest, false);
                    else File.Move(src, dest);
                }
            }
            catch { }
        }
        return true;
    }

    private static string EnsureUnique(string target, bool isDir)
    {
        if (!File.Exists(target) && !Directory.Exists(target)) return target;
        var dir = Path.GetDirectoryName(target) ?? "";
        var baseName = isDir ? Path.GetFileName(target) : Path.GetFileNameWithoutExtension(target);
        var ext = isDir ? "" : Path.GetExtension(target);
        for (var i = 1; i < 1000; i++)
        {
            var c = Path.Combine(dir, $"{baseName} ({i}){ext}");
            if (!File.Exists(c) && !Directory.Exists(c)) return c;
        }
        return target;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.EnumerateFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), false);
        foreach (var d in Directory.EnumerateDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    [StructLayout(LayoutKind.Sequential)] private readonly struct SIZE(int cx, int cy) { public readonly int cx = cx; public readonly int cy = cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct CMINVOKECOMMANDINFOEX { public int cbSize; public uint fMask; public IntPtr hwnd, lpVerb, lpParameters, lpDirectory; public int nShow; public uint dwHotKey; public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW; public int ptInvokeX, ptInvokeY; }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    private interface IImageList { int Add(IntPtr a, IntPtr b, out int c); int ReplaceIcon(int a, IntPtr b, out int c); int SetOverlayImage(int a, int b); int Replace(int a, IntPtr b, IntPtr c); int AddMasked(IntPtr a, uint b, out int c); int Draw(IntPtr a); int Remove(int a); [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon); }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E6-0000-0000-C000-000000000046")]
    private interface IShellFolder { void ParseDisplayName(IntPtr a, IntPtr b, [MarshalAs(UnmanagedType.LPWStr)] string c, ref uint d, out IntPtr e, ref uint f); void EnumObjects(IntPtr a, uint b, out IntPtr c); void BindToObject(IntPtr a, IntPtr b, ref Guid c, out IntPtr d); void BindToStorage(IntPtr a, IntPtr b, ref Guid c, out IntPtr d); [PreserveSig] int CompareIDs(IntPtr a, IntPtr b, IntPtr c); void CreateViewObject(IntPtr a, ref Guid b, out IntPtr c); void GetAttributesOf(uint a, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] b, ref uint c); void GetUIObjectOf(IntPtr a, uint b, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] c, ref Guid d, IntPtr e, out IntPtr f); void GetDisplayNameOf(IntPtr a, uint b, IntPtr c); void SetNameOf(IntPtr a, IntPtr b, [MarshalAs(UnmanagedType.LPWStr)] string c, uint d, out IntPtr e); }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214e4-0000-0000-c000-000000000046")]
    private interface IContextMenu { [PreserveSig] int QueryContextMenu(IntPtr a, uint b, uint c, uint d, uint e); void InvokeCommand(ref CMINVOKECOMMANDINFOEX p); void GetCommandString(UIntPtr a, uint b, IntPtr c, IntPtr d, uint e); }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW { void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder p, int c, IntPtr f, int fl); void GetIDList(out IntPtr p); void SetIDList(IntPtr p); void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder p, int c); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s); void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder p, int c); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s); void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder p, int c); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s); void GetHotkey(out short p); void SetHotkey(short w); void GetShowCmd(out int p); void SetShowCmd(int i); void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder p, int c, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i); void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int r); void Resolve(IntPtr h, int f); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll")] private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList? ppv);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory? ppv);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);
    [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}

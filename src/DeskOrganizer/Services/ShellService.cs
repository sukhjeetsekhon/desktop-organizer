using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DeskOrganizer.Services;

/// <summary>
/// Provides Windows Shell integration: high-DPI file icons/thumbnails via IShellItemImageFactory
/// and native Explorer right-click context menus via IContextMenu.
/// </summary>
public sealed class ShellService : IDisposable
{
    private readonly record struct IconKey(string Path, int Size, long LastWriteTicks);
    private readonly record struct RawBgraImage(int Width, int Height, byte[] Pixels);

    private readonly ConcurrentDictionary<IconKey, RawBgraImage> _cache = new();
    private readonly BlockingCollection<(string Path, int Size, long Ticks, TaskCompletionSource<RawBgraImage?> Tcs)> _queue = new();
    private readonly Thread _staThread;
    private bool _disposed;

    public ShellService()
    {
        _staThread = new Thread(StaWorkerLoop)
        {
            IsBackground = true,
            Name = "ShellIconStaWorker"
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    public async Task<ImageSource?> GetIconAsync(string path, int size)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        long ticks = 0;
        try
        {
            ticks = File.Exists(path)
                ? File.GetLastWriteTimeUtc(path).Ticks
                : Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path).Ticks : 0;
        }
        catch
        {
            // Ignore metadata access errors
        }

        var key = new IconKey(path.ToLowerInvariant(), size, ticks);
        if (!_cache.TryGetValue(key, out var raw))
        {
            var tcs = new TaskCompletionSource<RawBgraImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_queue.IsAddingCompleted)
            {
                _queue.Add((path, size, ticks, tcs));
            }
            else
            {
                return null;
            }

            var fetched = await tcs.Task;
            if (fetched is null) return null;
            raw = fetched.Value;
            _cache[key] = raw;
        }

        return CreateWriteableBitmap(raw);
    }

    public void ShowContextMenu(IntPtr ownerHwnd, string path, int screenX, int screenY)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        IntPtr pidl = IntPtr.Zero;
        IntPtr hMenu = IntPtr.Zero;
        IntPtr pFolderObj = IntPtr.Zero;
        IntPtr pContextMenuObj = IntPtr.Zero;

        try
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
                return;

            var iidShellFolder = typeof(IShellFolder).GUID;
            if (SHBindToParent(pidl, ref iidShellFolder, out pFolderObj, out var childPidl) != 0 || pFolderObj == IntPtr.Zero)
                return;

            var folder = (IShellFolder)Marshal.GetObjectForIUnknown(pFolderObj);
            var iidContextMenu = new Guid("000214e4-0000-0000-c000-000000000046");
            IntPtr[] apidl = [childPidl];

            folder.GetUIObjectOf(ownerHwnd, 1, apidl, ref iidContextMenu, IntPtr.Zero, out pContextMenuObj);
            if (pContextMenuObj == IntPtr.Zero) return;

            var contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown(pContextMenuObj);
            hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return;

            const uint CMF_NORMAL = 0x00000000;
            const uint CMF_EXPLORE = 0x00000004;
            contextMenu.QueryContextMenu(hMenu, 0, 1, 0x7FFF, CMF_NORMAL | CMF_EXPLORE);

            const uint TPM_RETURNCMD = 0x0100;
            const uint TPM_RIGHTBUTTON = 0x0002;
            var cmd = TrackPopupMenuEx(hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenX, screenY, ownerHwnd, IntPtr.Zero);
            if (cmd > 0)
            {
                var ici = new CMINVOKECOMMANDINFOEX
                {
                    cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                    fMask = 0x00004000, // CMIC_MASK_UNICODE
                    hwnd = ownerHwnd,
                    lpVerb = new IntPtr(cmd - 1),
                    lpVerbW = new IntPtr(cmd - 1),
                    nShow = 1 // SW_SHOWNORMAL
                };
                contextMenu.InvokeCommand(ref ici);
            }
        }
        catch
        {
            // Ignore shell context menu failures
        }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            if (pContextMenuObj != IntPtr.Zero) Marshal.Release(pContextMenuObj);
            if (pFolderObj != IntPtr.Zero) Marshal.Release(pFolderObj);
            if (pidl != IntPtr.Zero) ILFree(pidl);
        }
    }

    private void StaWorkerLoop()
    {
        foreach (var (path, size, _, tcs) in _queue.GetConsumingEnumerable())
        {
            try
            {
                var img = ExtractShellImage(path, size);
                tcs.TrySetResult(img);
            }
            catch
            {
                tcs.TrySetResult(null);
            }
        }
    }

    private static RawBgraImage? ExtractShellImage(string path, int size)
    {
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

            var ext = Path.GetExtension(path).ToLowerInvariant();
            var isMediaThumbnail = ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp"
                or ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".pdf";

            var flags = isMediaThumbnail
                ? SIIGBF_RESIZETOFIT | SIIGBF_BIGGERSIZEOK
                : SIIGBF_RESIZETOFIT | SIIGBF_ICONONLY | SIIGBF_SCALEUP;

            var hr = factory.GetImage(new SIZE(size, size), flags, out hBitmap);
            if ((hr != 0 || hBitmap == IntPtr.Zero) && !isMediaThumbnail)
            {
                hr = factory.GetImage(new SIZE(size, size), SIIGBF_RESIZETOFIT | SIIGBF_BIGGERSIZEOK, out hBitmap);
            }
            if (hr != 0 || hBitmap == IntPtr.Zero)
                return null;

            return HBitmapToBgra(hBitmap);
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    private static RawBgraImage? HBitmapToBgra(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out var bmp) == 0)
            return null;

        var width = bmp.bmWidth;
        var height = Math.Abs(bmp.bmHeight);
        if (width <= 0 || height <= 0) return null;

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            }
        };

        var pixels = new byte[width * height * 4];
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            var lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, 0);
            return lines > 0 ? new RawBgraImage(width, height, pixels) : null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    private static WriteableBitmap CreateWriteableBitmap(RawBgraImage raw)
    {
        var wb = new WriteableBitmap(raw.Width, raw.Height);
        using var stream = wb.PixelBuffer.AsStream();
        stream.Write(raw.Pixels, 0, raw.Pixels.Length);
        return wb;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
    }

    #region Native Shell & GDI Interop

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SIZE(int cx, int cy)
    {
        public readonly int cx = cx;
        public readonly int cy = cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr lpTitle;
        public IntPtr lpVerbW;
        public IntPtr lpParametersW;
        public IntPtr lpDirectoryW;
        public IntPtr lpTitleW;
        public int ptInvokeX;
        public int ptInvokeY;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    private interface IShellFolder
    {
        void ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        void EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        void GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);
        void GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
        void GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);
        void SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214e4-0000-0000-c000-000000000046")]
    private interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        void InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        void GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory? ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    #endregion
}

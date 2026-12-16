using System.Runtime.InteropServices;

namespace DeskOrganizer.Services;

/// <summary>
/// Provides Windows Virtual Desktop awareness using the documented IVirtualDesktopManager COM interface.
/// </summary>
public sealed class VirtualDesktopService
{
    private readonly IVirtualDesktopManager? _manager;

    public VirtualDesktopService()
    {
        try
        {
            _manager = (IVirtualDesktopManager)new VirtualDesktopManager();
        }
        catch
        {
            _manager = null;
        }
    }

    public bool IsOnCurrentDesktop(IntPtr hwnd)
    {
        if (_manager is null || hwnd == IntPtr.Zero) return true;
        try
        {
            return _manager.IsWindowOnCurrentVirtualDesktop(hwnd, out var onCurrent) == 0 && onCurrent;
        }
        catch
        {
            return true;
        }
    }

    public Guid? GetWindowDesktopId(IntPtr hwnd)
    {
        if (_manager is null || hwnd == IntPtr.Zero) return null;
        try
        {
            return _manager.GetWindowDesktopId(hwnd, out var id) == 0 ? id : null;
        }
        catch
        {
            return null;
        }
    }

    public void MoveWindowToDesktop(IntPtr hwnd, Guid desktopId)
    {
        if (_manager is null || hwnd == IntPtr.Zero) return;
        try
        {
            _manager.MoveWindowToDesktop(hwnd, ref desktopId);
        }
        catch
        {
            // Ignore COM failures
        }
    }

    [ComImport]
    [Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManager { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b")]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);
        [PreserveSig]
        int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
        [PreserveSig]
        int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }
}

using System.Runtime.InteropServices;

namespace DeskOrganizer.Interop;

/// <summary>
/// Win32 interop helpers to keep organizer panels pinned to the desktop layer (HWND_BOTTOM),
/// hidden from Alt+Tab and the Taskbar (WS_EX_TOOLWINDOW), borderless without the DWM top strip,
/// and resilient to Win+D.
/// </summary>
public sealed class Win32WindowHelper : IDisposable
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const uint LWA_COLORKEY = 0x00000001;
    private const uint LWA_ALPHA = 0x00000002;

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_ERASEBKGND = 0x0014;
    private const uint WM_WINDOWPOSCHANGING = 0x0046;
    private const uint WM_NCCALCSIZE = 0x0083;
    private const uint WM_NCHITTEST = 0x0084;
    private const uint WM_NCACTIVATE = 0x0086;

    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;

    private static readonly IntPtr HWND_BOTTOM = new(1);
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private readonly IntPtr _hwnd;
    private readonly SUBCLASSPROC _subclassProc;
    private bool _pinToBottom = true;
    private bool _allowEdgeResize = true;
    private bool _transparentBehind;
    private bool _disposed;

    public bool AllowEdgeResize
    {
        get => _allowEdgeResize;
        set => _allowEdgeResize = value;
    }

    public Win32WindowHelper(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _subclassProc = SubclassWndProc;
        ApplyWindowStyles();
        SetWindowSubclass(_hwnd, _subclassProc, nuint.Zero, IntPtr.Zero);
        ExtendDwmFrame();
        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public bool PinToBottom
    {
        get => _pinToBottom;
        set
        {
            _pinToBottom = value;
            if (value)
            {
                SendToBottom();
            }
            else
            {
                SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
    }

    public void SetWindowOpacity(double opacity)
    {
        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        if (opacity >= 0.999)
        {
            if ((exStyle & WS_EX_LAYERED) != 0)
            {
                SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle & ~WS_EX_LAYERED));
            }
            return;
        }

        if ((exStyle & WS_EX_LAYERED) == 0)
        {
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_LAYERED));
        }

        var alpha = (byte)(Math.Clamp(opacity, 0.15, 1.0) * 255);
        SetLayeredWindowAttributes(_hwnd, 0, alpha, LWA_ALPHA);
    }

    public void SetColorKeyTransparency(bool enabled, byte r = 1, byte g = 2, byte b = 3)
    {
        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        if (enabled)
        {
            if ((exStyle & WS_EX_LAYERED) == 0)
            {
                SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_LAYERED));
            }
            uint colorRef = (uint)(r | (g << 8) | (b << 16));
            SetLayeredWindowAttributes(_hwnd, colorRef, 255, LWA_COLORKEY);
        }
        else if ((exStyle & WS_EX_LAYERED) != 0)
        {
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle & ~WS_EX_LAYERED));
        }
    }

    public void SetTransparentBehind(bool enabled)
    {
        _transparentBehind = enabled;
        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        if (enabled)
        {
            var accent = new AccentPolicy
            {
                AccentState = 2, // ACCENT_ENABLE_TRANSPARENTGRADIENT
                AccentFlags = 2,
                GradientColor = 0x00000000 // Fully transparent ARGB
            };
            var accentSize = Marshal.SizeOf<AccentPolicy>();
            var accentPtr = Marshal.AllocHGlobal(accentSize);
            try
            {
                Marshal.StructureToPtr(accent, accentPtr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    SizeOfData = accentSize,
                    Data = accentPtr
                };
                var ok = SetWindowCompositionAttribute(_hwnd, ref data);
                TrueTransparentBackdrop.LogDiag($"SetWindowCompositionAttribute(TRANSPARENTGRADIENT) ok={ok}");
            }
            finally
            {
                Marshal.FreeHGlobal(accentPtr);
            }

            ExtendDwmFrame();
            var rgn = CreateRectRgn(-2, -2, -1, -1);
            var bb = new DWM_BLURBEHIND
            {
                dwFlags = 0x00000001 | 0x00000002, // DWM_BB_ENABLE | DWM_BB_BLURREGION
                fEnable = true,
                hRgnBlur = rgn
            };
            var hr = DwmEnableBlurBehindWindow(_hwnd, ref bb);
            DeleteObject(rgn);
            var updatedEx = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            var style = GetWindowLongPtr(_hwnd, GWL_STYLE).ToInt64();
            TrueTransparentBackdrop.LogDiag($"SetTransparentBehind(true) HR=0x{hr:X8} | GWL_STYLE=0x{style:X} | GWL_EXSTYLE=0x{updatedEx:X}");
        }
        else
        {
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle & ~WS_EX_NOREDIRECTIONBITMAP));
            var bb = new DWM_BLURBEHIND
            {
                dwFlags = 0x00000001, // DWM_BB_ENABLE
                fEnable = false,
                hRgnBlur = IntPtr.Zero
            };
            var hr = DwmEnableBlurBehindWindow(_hwnd, ref bb);
            TrueTransparentBackdrop.LogDiag($"SetTransparentBehind(false) HR=0x{hr:X8}");
        }
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public void SendToBottom()
    {
        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void SetPeekTopmost(bool peek)
    {
        if (peek)
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else if (_pinToBottom)
        {
            SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SendToBottom();
        }
        else
        {
            SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void ApplyWindowStyles()
    {
        var style = GetWindowLongPtr(_hwnd, GWL_STYLE).ToInt64();
        style &= ~WS_CAPTION;
        SetWindowLongPtr(_hwnd, GWL_STYLE, new IntPtr(style));

        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW;
        exStyle &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private void ExtendDwmFrame()
    {
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);
    }

    private IntPtr SubclassWndProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_NCCALCSIZE && wParam != IntPtr.Zero)
        {
            // Eliminate the DWM non-client top border/white strip completely
            return IntPtr.Zero;
        }

        if (uMsg == WM_ERASEBKGND && _transparentBehind)
        {
            return new IntPtr(1);
        }

        if (uMsg == WM_NCACTIVATE)
        {
            return new IntPtr(1);
        }

        if (uMsg == WM_NCHITTEST && _allowEdgeResize)
        {
            var lp = lParam.ToInt64();
            var screenX = (short)(lp & 0xFFFF);
            var screenY = (short)((lp >> 16) & 0xFFFF);
            if (GetWindowRect(hWnd, out var rc))
            {
                const int border = 8;
                var onLeft = screenX >= rc.Left && screenX < rc.Left + border;
                var onRight = screenX <= rc.Right && screenX > rc.Right - border;
                var onTop = screenY >= rc.Top && screenY < rc.Top + border;
                var onBottom = screenY <= rc.Bottom && screenY > rc.Bottom - border;

                if (onTop && onLeft) return new IntPtr(HTTOPLEFT);
                if (onTop && onRight) return new IntPtr(HTTOPRIGHT);
                if (onBottom && onLeft) return new IntPtr(HTBOTTOMLEFT);
                if (onBottom && onRight) return new IntPtr(HTBOTTOMRIGHT);
                if (onLeft) return new IntPtr(HTLEFT);
                if (onRight) return new IntPtr(HTRIGHT);
                if (onTop) return new IntPtr(HTTOP);
                if (onBottom) return new IntPtr(HTBOTTOM);
            }
        }

        if (uMsg == WM_WINDOWPOSCHANGING && _pinToBottom && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            pos.hwndInsertAfter = HWND_BOTTOM;
            Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
        }
        else if (uMsg == WM_DESTROY)
        {
            RemoveWindowSubclass(hWnd, _subclassProc, uIdSubclass);
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RemoveWindowSubclass(_hwnd, _subclassProc, nuint.Zero);
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_BLURBEHIND
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fEnable;
        public IntPtr hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fTransitionOnMaximized;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(IntPtr hWnd, ref DWM_BLURBEHIND pBlurBehind);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, nuint uIdSubclass, IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
}

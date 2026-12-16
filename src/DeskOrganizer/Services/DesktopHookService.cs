using System.Runtime.InteropServices;
using System.Text;

namespace DeskOrganizer.Services;

/// <summary>
/// Manages global hotkeys (Peek, Toggle All, Page Left/Right) and low-level desktop double-click detection
/// on a dedicated background message-pump thread so UI work never lags the system mouse cursor.
/// </summary>
public sealed class DesktopHookService : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_HOTKEY = 0x0312;
    private const uint WM_QUIT = 0x0012;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    private const int HOTKEY_TOGGLE_ALL = 1;
    private const int HOTKEY_PEEK = 2;
    private const int HOTKEY_PAGE_PREV = 3;
    private const int HOTKEY_PAGE_NEXT = 4;

    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly Action _onToggleAll;
    private readonly Action _onPeekToggle;
    private readonly Action<int> _onSwitchPage;
    private readonly Func<bool> _isDoubleClickEnabled;

    private readonly WndProcDelegate _wndProc;
    private readonly LowLevelMouseProc _mouseProc;
    private readonly Thread _hookThread;
    private uint _hookThreadId;
    private IntPtr _msgHwnd;
    private IntPtr _mouseHook;
    private long _lastDesktopClickTick;
    private int _lastClickX;
    private int _lastClickY;
    private bool _disposed;

    public DesktopHookService(
        Action onToggleAll,
        Action onPeekToggle,
        Action<int> onSwitchPage,
        Func<bool> isDoubleClickEnabled)
    {
        _onToggleAll = onToggleAll;
        _onPeekToggle = onPeekToggle;
        _onSwitchPage = onSwitchPage;
        _isDoubleClickEnabled = isDoubleClickEnabled;

        _wndProc = MessageWindowProc;
        _mouseProc = MouseHookProc;

        _hookThread = new Thread(HookThreadLoop)
        {
            IsBackground = true,
            Name = "DeskOrganizer_HookPump",
            Priority = ThreadPriority.Highest
        };
        _hookThread.Start();
    }

    private void HookThreadLoop()
    {
        _hookThreadId = GetCurrentThreadId();
        CreateMessageWindow();
        RegisterHotkeys();
        InstallMouseHook();

        while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        CleanupHooks();
    }

    private void CreateMessageWindow()
    {
        var className = "DeskOrganizer_HookMsgWindow";
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            lpszClassName = className
        };
        RegisterClassEx(ref wc);
        _msgHwnd = CreateWindowEx(0, className, string.Empty, 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    private void RegisterHotkeys()
    {
        if (_msgHwnd == IntPtr.Zero) return;
        RegisterHotKey(_msgHwnd, HOTKEY_TOGGLE_ALL, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x44); // Ctrl+Alt+D
        RegisterHotKey(_msgHwnd, HOTKEY_PEEK, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x20);       // Ctrl+Alt+Space
        RegisterHotKey(_msgHwnd, HOTKEY_PAGE_PREV, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x25);  // Ctrl+Alt+Left
        RegisterHotKey(_msgHwnd, HOTKEY_PAGE_NEXT, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x27);  // Ctrl+Alt+Right
    }

    private void InstallMouseHook()
    {
        var hMod = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
    }

    private IntPtr MessageWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case HOTKEY_TOGGLE_ALL:
                    _onToggleAll();
                    break;
                case HOTKEY_PEEK:
                    _onPeekToggle();
                    break;
                case HOTKEY_PAGE_PREV:
                    _onSwitchPage(-1);
                    break;
                case HOTKEY_PAGE_NEXT:
                    _onSwitchPage(1);
                    break;
            }
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isDoubleClickEnabled() && wParam.ToInt32() == WM_LBUTTONDOWN)
        {
            var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var now = Environment.TickCount64;
            var dblTime = GetDoubleClickTime();

            if (now - _lastDesktopClickTick <= dblTime &&
                Math.Abs(hookStruct.pt.X - _lastClickX) <= 6 &&
                Math.Abs(hookStruct.pt.Y - _lastClickY) <= 6)
            {
                _lastDesktopClickTick = 0;
                var pt = hookStruct.pt;
                // Offload WindowFromPoint/GetClassName so the hook returns immediately
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (IsPointOnDesktop(pt))
                    {
                        _onToggleAll();
                    }
                });
            }
            else
            {
                _lastDesktopClickTick = now;
                _lastClickX = hookStruct.pt.X;
                _lastClickY = hookStruct.pt.Y;
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static bool IsPointOnDesktop(POINT pt)
    {
        var hwnd = WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;

        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        var cls = sb.ToString();
        return cls is "SysListView32" or "FolderView" or "WorkerW" or "Progman" or "SHELLDLL_DefView";
    }

    private void CleanupHooks()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_msgHwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_msgHwnd, HOTKEY_TOGGLE_ALL);
            UnregisterHotKey(_msgHwnd, HOTKEY_PEEK);
            UnregisterHotKey(_msgHwnd, HOTKEY_PAGE_PREV);
            UnregisterHotKey(_msgHwnd, HOTKEY_PAGE_NEXT);
            DestroyWindow(_msgHwnd);
            _msgHwnd = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT Point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
}

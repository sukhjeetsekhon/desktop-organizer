# DeskOrganizer — Architecture & Implementation Plan

## 1. Overview & Goals
A lightweight, highly customizable Windows desktop organizer inspired by **DeskFrame** and **Stardock Fences 7**, built with **C# / .NET 9** and **WinUI 3 (Windows App SDK, unpackaged)**.

---

## 2. Core Requirements

### Platform & Packaging
- **OS:** Windows 10 / 11 (x64)
- **Framework:** `.NET 9` (`net9.0-windows10.0.22621.0`), **WinUI 3 / Windows App SDK**
- **Packaging:** Unpackaged (`WindowsPackageType=None`) for clean Win32 hooks, Shell/COM interop, portable/JSON config (`%AppData%\DeskOrganizer\config.json`), and Registry `Run` auto-start.

### Desktop Integration & Window Layering
- **Desktop-Pinned:** Panels sit behind normal application windows (`HWND_BOTTOM` via `WM_WINDOWPOSCHANGING` subclassing), are hidden from Taskbar and `Alt+Tab` (`WS_EX_TOOLWINDOW`), and remain visible on `Win+D` (Show Desktop).
- **Bring to Front / Peek:** Per-panel toggle to bring to front, plus a global **Peek** hotkey to temporarily raise all panels above open windows.
- **Desktop Pages & Virtual Desktops:** Support multiple horizontal **Desktop Pages** of panel layouts, plus per-panel **Windows Virtual Desktop** assignment (all desktops or a specific desktop).

### Multi-Tab Panels (Hybrid Content)
- **Mixed Tabs:** Each panel has a reorderable tab strip where each tab can independently be:
  - **Folder Portal:** Live view of a real directory on disk (`FileSystemWatcher`).
  - **Virtual Group:** Curated collection of file, folder, and URL shortcuts stored in JSON.
- **Drag-to-Tab:** Dragging items onto another tab header moves/adds them to that tab.
- **Subfolder Click Behavior (Configurable per Panel):** Navigate inside the tab (with Back/Up breadcrumbs) or open in Windows File Explorer.

### Search (Panel & Subfolders)
- **Instant Type-to-Filter:** Typing while focused/hovered filters items immediately, with optional **Regex** mode.
- **Subfolder Search:** Searches **Active Tab + Subfolders** by default, with a quick toggle to search **All Tabs in the Panel**. Subfolder matches display their relative path subtitle.

### Per-Panel Live Customization (`⚙` Gear Flyout)
Each panel has a header gear icon opening a cached, uncropped (`ShouldConstrainToRootBounds = false`) live-preview customization drawer (with reusable **Style Presets**, **JSON Export/Import**, and **Reset to Default**):
- **Infill & Backdrop:** `Acrylic`, `Mica`, `Solid`, or `Transparent` (true per-pixel see-through to Desktop wallpaper/windows via `TransparentBackdrop` + `DwmEnableBlurBehindWindow`), infill opacity, **Panel Title Color**, **Tab Strip Color/Opacity**, **Active Tab Highlight**, **Tab Text Color**, and **Custom Background Image** (PNG/JPG/GIF/WebP with stretch mode & overlay tint/opacity). Backdrop is only reassigned when `BackdropMode` changes to prevent white flashing.
- **Direct Numeric Inputs:** Every slider includes a synchronized `NumberBox` for exact value entry.
- **Border & Shape:** Border color, thickness, and corner radius, with `WM_NCCALCSIZE` + `DwmExtendFrameIntoClientArea` removing the DWM top strip.
- **Custom Shadow:** Composition `DropShadow` with customizable color, blur radius, opacity, and X/Y offset.
- **Layout, Preview & Typography:** High-DPI Shell icons, icon size (`Ctrl+Scroll` or slider/input), grid spacing, label font/color, show/hide file extensions, show/hide hidden files, and collapsible **File/Media Preview** (text/code, image, video).
- **Behavior:** Magnetic edge snapping, position/size locking, animated collapse/roll-up chevron, **Roll-up on hover**, **Keep Forward history at root** option, Go-to-Root (`Home`), breadcrumb drop-to-move, universal drag-to-reorder, and desktop double-click / hotkey to hide/show all panels.

### Windows Shell & Drag-and-Drop
- **Shell Integration:** Real system icons & thumbnails (`IShellItemImageFactory`), native right-click Explorer context menu (`IContextMenu`), and double-click launch.
- **External Drag & Drop (Explorer / Desktop ↔ Panels):**
  - **Smart Folder Drop:** Dropping a folder onto a panel's **tab strip** creates a new Folder Portal tab; dropping it into the **panel body** adds/moves it as an item in the active tab.
  - **Folder Portal Body Drop:** Standard Windows Explorer semantics (`Move` on same drive, `Copy` on different drive; `Ctrl` = Copy, `Shift` = Move, `Alt` = Create `.lnk` shortcut).
  - **Virtual Group Body Drop:** Adds a reference/shortcut without moving the source file on disk.
  - **Reverse Drag-Out:** Drag items out of any panel back to File Explorer or the Desktop (`CF_HDROP`).
  - **Desktop-Level Creation:** Marquee-drag on empty Desktop space (with modifier) to create a new panel, or drag a folder onto empty Desktop space / tray icon to spawn a new Folder Portal panel.
- **Internal Drag & Drop:** Reorder items in Virtual Groups and drag items between panels or onto tab headers.

---

## 3. Solution Structure

```text
DeskOrganizer.sln
└── src/
    └── DeskOrganizer/
        ├── DeskOrganizer.csproj
        ├── App.xaml / App.xaml.cs          # Single-instance mutex, tray icon, boot
        ├── Models/
        │   ├── AppConfig.cs                # Global settings, hotkeys, portable mode
        │   ├── PanelConfig.cs              # Bounds, PageIndex, VirtualDesktopId, lock/roll-up,
        │   │                               # SubfolderNavMode, PanelStyleConfig, List<TabConfig>
        │   ├── PanelStyleConfig.cs         # Backdrop, infill, background image, border,
        │   │                               # shadow, icon size, spacing, typography
        │   ├── StylePreset.cs              # Named reusable PanelStyleConfig presets
        │   ├── TabConfig.cs                # TabId, Title, TabType, FolderPath, Items
        │   └── FrameItem.cs                # Path, display name, sort order, metadata
        ├── Services/
        │   ├── ConfigService.cs            # Atomic JSON persistence
        │   ├── FrameManager.cs             # Panel lifecycle, Z-order, snapping, Peek
        │   ├── DesktopPageService.cs       # Horizontal Desktop Pages management
        │   ├── PresetService.cs            # Style preset save/load/apply
        │   ├── ShellService.cs             # Icons/thumbnails, IContextMenu, ShellExecute
        │   ├── FolderWatcherService.cs     # Debounced FileSystemWatcher per Folder Portal
        │   ├── SearchService.cs            # Async debounced recursive subfolder search
        │   ├── DesktopHookService.cs       # WH_MOUSE_LL (desktop double-click) & hotkeys
        │   ├── VirtualDesktopService.cs    # IVirtualDesktopManager COM interop
        │   └── StartupService.cs           # HKCU\...\Run registry auto-start
        ├── Interop/
        │   ├── Win32WindowHelper.cs        # HWND_BOTTOM, WS_EX_TOOLWINDOW, WndProc subclassing
        │   └── NativeMethods.cs            # CsWin32 / P/Invoke declarations
        ├── ViewModels/
        │   ├── FrameViewModel.cs           # Tabs, items, search, icon size, roll-up state
        │   └── SettingsViewModel.cs        # Global & preset settings
        └── Views/
            ├── FrameWindow.xaml            # Frameless transparent window + DropShadow + TabView + GridView
            ├── PanelSettingsFlyout.xaml    # Live-updating per-panel customization drawer
            ├── SettingsWindow.xaml         # Global settings & preset manager
            └── TrayIconHost.cs             # System tray icon & quick actions
```

---

## 4. Phased Implementation Plan

1. **Phase 1 — Project Scaffold & Desktop-Pinned Window**
   - Initialize unpackaged `.NET 9` WinUI 3 project (`Microsoft.WindowsAppSDK`, `Microsoft.Windows.CsWin32`, `CommunityToolkit.Mvvm`, `H.NotifyIcon.WinUI`).
   - Implement `Win32WindowHelper` (`HWND_BOTTOM`, `WS_EX_TOOLWINDOW`, `Win+D` resilience) and `FrameWindow` with transparent outer shadow margin + Composition `DropShadow`.
   - Implement `TrayIconHost` and single-instance startup.
2. **Phase 2 — Multi-Tab Content & Windows Shell Integration**
   - Implement `ConfigService`, `TabConfig` (Folder Portal + Virtual Group), `FolderWatcherService`, and `ShellService` (icons/thumbnails, `IContextMenu`, launch).
3. **Phase 3 — Search, Drag-and-Drop & Fences Behaviors**
   - Implement `SearchService` (active tab + subfolder + all-tabs toggle, regex, relative path subtitles).
   - Implement full drag & drop (Explorer/Desktop $\leftrightarrow$ panels, tab headers, internal reorder).
   - Add `Ctrl+Scroll` icon resizing, roll-up on hover, magnetic snapping, locking, Peek hotkey, `DesktopPageService`, and `VirtualDesktopService`.
4. **Phase 4 — Per-Panel Live Customization & Presets**
   - Build `PanelSettingsFlyout` with live bindings for infill, custom background images, borders, shadows, typography, and `PresetService`.
   - Build `SettingsWindow`, `StartupService`, and verify multi-monitor DPI scaling.

# DeskOrganizer

A lightweight, highly customizable Windows desktop organizer inspired by **DeskFrame** and **Stardock Fences 7**, built with **C# / .NET 9** and **WinUI 3 (Windows App SDK, unpackaged)**.

## Key Features
- **Multi-Tab Desktop Panels:** Mix **Folder Portals** (live `FileSystemWatcher`) and **Virtual Groups** inside any panel, with drag-to-reorder support in both Folder Portals and Virtual Groups.
- **In-Panel Folder Navigation & History:** Double-click folders (or `.lnk` folder shortcuts) to browse inside the panel with Back, Forward, Go-to-Root (`Home`), clickable breadcrumbs (supporting drag-and-drop onto any parent breadcrumb to move files/subfolders), mouse `XButton1/XButton2`, and `Alt+Left`/`Alt+Right` shortcuts.
- **Inline File & Media Preview:** Selecting text/code, image, or video files opens a collapsible preview pane inside the panel (enabled by default, toggleable per panel).
- **Instant & Subfolder Search:** Type-to-filter across the active tab and all subfolders (including OneDrive folders), with an **All Tabs** toggle and **Regex (`.*`)** support.
- **Explorer Drag & Drop:** Drag files/folders from File Explorer or the Desktop onto the tab strip (creates a new Folder Portal tab), onto a specific tab button, onto breadcrumb segments, or into the panel body; drag items out back to Explorer/Desktop.
- **Full Per-Panel Customization (`⚙` Fast Uncropped Flyout):**
  - **Backdrops:** `Acrylic`, `Mica`, `Solid`, and **`Transparent` (See-Through)** via DWM per-pixel alpha compositing so the desktop wallpaper or windows behind the panel show through.
  - **Colors, Tab Strip, Title, Border, Shadow & Background Image:** Customize panel title text color, tab strip background/opacity, active tab highlight, tab text color, live color pickers, sliders + direct `NumberBox` inputs, custom background image, and Composition `DropShadow` without white-flash on updates.
  - **High-DPI Icons:** Crisp, high-resolution Windows Shell icons and thumbnails scaled to display DPI.
  - **Presets, JSON Export/Import & Reset:** Save/apply style presets, export/import styles or full backups as JSON, and reset panel styles or global settings to defaults.
- **Fences 7 Behaviors:** Desktop-pinned (`HWND_BOTTOM`, hidden from Taskbar/`Alt+Tab`, `Win+D` resilient), animated collapse/expand chevron, Roll Up on Hover, Magnetic Edge Snapping, Desktop Pages, Virtual Desktops, double-click desktop to hide/show, and **Run on Windows Startup**.

## Build & Run (WPF — True Transparent Background + 100% Opaque Icons)
```powershell
dotnet run --project src\DeskOrganizer.Wpf\DeskOrganizer.Wpf.csproj
```

## Create / Update Desktop Shortcut
Double-click or run [create_desktop_shortcut.bat](create_desktop_shortcut.bat) to build the latest WPF version and automatically create/update `DeskOrganizer.lnk` on your Desktop (works with both local and OneDrive-synced Desktops):
```powershell
.\create_desktop_shortcut.bat
```

### Scrolling Shortcuts
- **Mouse Wheel:** Scroll vertically (automatically scrolls horizontally if content only overflows horizontally).
- **Shift + Mouse Wheel:** Scroll horizontally in the panel (including Freeform / Snap-to-Grid modes).
- **Tab Strip Mouse Wheel:** Scroll horizontally through tabs.
- **Ctrl + Mouse Wheel:** Resize icons live.

## Run Automated Tests
```powershell
dotnet run --project tests\DeskOrganizer.Tests\DeskOrganizer.Tests.csproj --no-restore -p:Platform=x64
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the full architecture and design specification.

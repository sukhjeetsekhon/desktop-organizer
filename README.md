# DeskOrganizer

A lightweight, highly customizable Windows desktop organizer inspired by **DeskFrame** and **Stardock Fences 7**, built with **C# / .NET 9** and **WinUI 3 (Windows App SDK, unpackaged)**.

## Key Features
- **Multi-Tab Desktop Panels:** Mix **Folder Portals** (live `FileSystemWatcher`) and **Virtual Groups** (curated shortcuts with drag-to-reorder) inside any panel.
- **In-Panel Folder Navigation & History:** Double-click folders (or `.lnk` folder shortcuts) to browse inside the panel with Back/Forward/Up history, clickable breadcrumbs, mouse `XButton1/XButton2`, and `Alt+Left`/`Alt+Right` shortcuts. (Optional setting to keep Forward history at the root folder.)
- **Instant & Subfolder Search:** Type-to-filter across the active tab and all subfolders (including OneDrive folders), with an **All Tabs** toggle and **Regex (`.*`)** support.
- **Explorer Drag & Drop:** Drag files/folders from File Explorer or the Desktop onto the tab strip (creates a new Folder Portal tab), onto a specific tab button, or into the panel body; drag items out back to Explorer/Desktop.
- **Full Per-Panel Customization (`⚙` Flyout):**
  - **Backdrops:** `Acrylic`, `Mica`, `Solid`, and **`Transparent` (See-Through)** to show the desktop wallpaper or windows behind the panel.
  - **Colors, Border, Shadow & Background Image:** Live color pickers, sliders + direct `NumberBox` inputs for every numeric value, custom background image (`PNG`/`JPG`/`GIF`/`WebP`), and Composition `DropShadow`.
  - **Presets, JSON Export/Import & Reset:** Save/apply style presets, export/import styles or full backups as JSON, and reset panel styles or global settings to defaults.
- **Fences 7 Behaviors:** Desktop-pinned (`HWND_BOTTOM`, hidden from Taskbar/`Alt+Tab`, `Win+D` resilient), animated collapse/expand chevron, Roll Up on Hover, Magnetic Edge Snapping, Desktop Pages, Virtual Desktops, double-click desktop to hide/show, and **Run on Windows Startup**.

## Build & Run
```powershell
dotnet restore src\DeskOrganizer\DeskOrganizer.csproj
dotnet run --project src\DeskOrganizer\DeskOrganizer.csproj --no-restore -p:Platform=x64
```

## Run Automated Tests
```powershell
dotnet run --project tests\DeskOrganizer.Tests\DeskOrganizer.Tests.csproj --no-restore -p:Platform=x64
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the full architecture and design specification.

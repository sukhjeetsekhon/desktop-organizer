using DeskOrganizer.Models;
using DeskOrganizer.Views;
using Windows.Graphics;

namespace DeskOrganizer.Services;

/// <summary>
/// Manages all open desktop panel windows, magnetic snapping, Desktop Pages, Peek, and persistence.
/// </summary>
public sealed class FrameManager : IDisposable
{
    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly ShellService _shellService = new();
    private readonly SearchService _searchService = new();
    private readonly DragDropService _dragDropService = new();
    private readonly VirtualDesktopService _virtualDesktopService = new();
    private readonly PresetService _presetService;
    private readonly List<FrameWindow> _windows = [];
    private bool _isPeeking;

    public FrameManager(ConfigService configService, AppConfig config)
    {
        _configService = configService;
        _config = config;
        _presetService = new PresetService(_config, SaveConfig);
    }

    public AppConfig Config => _config;
    public IReadOnlyList<FrameWindow> Windows => _windows;

    public void InitializePanels()
    {
        foreach (var panelConfig in _config.Panels)
        {
            if (panelConfig.PageIndex == _config.ActivePageIndex)
            {
                SpawnPanel(panelConfig);
            }
        }
    }

    public FrameWindow CreateNewPanel(string title = "New Panel", string? initialFolderPath = null)
    {
        var folder = initialFolderPath ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var panelConfig = new PanelConfig
        {
            Title = title,
            X = 120 + (_windows.Count * 30),
            Y = 120 + (_windows.Count * 30),
            PageIndex = _config.ActivePageIndex,
            Tabs =
            [
                new TabConfig
                {
                    Title = Path.GetFileName(folder) is { Length: > 0 } name ? name : "Folder",
                    TabType = TabType.FolderPortal,
                    FolderPath = folder
                }
            ]
        };

        _config.PanelsHidden = false;
        _config.Panels.Add(panelConfig);
        SaveConfig();
        return SpawnPanel(panelConfig);
    }

    public void DeletePanel(FrameWindow window)
    {
        _windows.Remove(window);
        _config.Panels.Remove(window.Config);
        SaveConfig();
        window.Close();
    }

    public void SwitchPage(int delta)
    {
        var nextPage = Math.Max(0, _config.ActivePageIndex + delta);
        if (nextPage == _config.ActivePageIndex) return;

        _config.ActivePageIndex = nextPage;
        foreach (var win in _windows.ToList())
        {
            win.Close();
        }
        _windows.Clear();

        InitializePanels();
        SaveConfig();
    }

    public void ToggleAllPanels()
    {
        _config.PanelsHidden = !_config.PanelsHidden;
        foreach (var win in _windows)
        {
            if (_config.PanelsHidden)
                win.AppWindow.Hide();
            else
                win.AppWindow.Show();
        }
        SaveConfig();
    }

    public void TogglePeek()
    {
        _isPeeking = !_isPeeking;
        foreach (var win in _windows)
        {
            if (_isPeeking && _config.PanelsHidden)
                win.AppWindow.Show();
            else if (!_isPeeking && _config.PanelsHidden)
                win.AppWindow.Hide();

            win.SetPeek(_isPeeking);
        }
    }

    public PointInt32 SnapPosition(FrameWindow moving, int desiredX, int desiredY)
    {
        if (!_config.MagneticSnapping) return new PointInt32(desiredX, desiredY);

        var threshold = (int)_config.SnapThreshold;
        var w = moving.AppWindow.Size.Width;
        var h = moving.AppWindow.Size.Height;

        int snappedX = desiredX;
        int snappedY = desiredY;

        foreach (var other in _windows)
        {
            if (ReferenceEquals(other, moving)) continue;

            var ox = other.AppWindow.Position.X;
            var oy = other.AppWindow.Position.Y;
            var ow = other.AppWindow.Size.Width;
            var oh = other.AppWindow.Size.Height;

            if (Math.Abs(desiredX - (ox + ow)) <= threshold) snappedX = ox + ow;
            else if (Math.Abs((desiredX + w) - ox) <= threshold) snappedX = ox - w;
            else if (Math.Abs(desiredX - ox) <= threshold) snappedX = ox;

            if (Math.Abs(desiredY - (oy + oh)) <= threshold) snappedY = oy + oh;
            else if (Math.Abs((desiredY + h) - oy) <= threshold) snappedY = oy - h;
            else if (Math.Abs(desiredY - oy) <= threshold) snappedY = oy;
        }

        return new PointInt32(snappedX, snappedY);
    }

    public void ApplyStyleToAll(PanelStyleConfig sourceStyle)
    {
        foreach (var panel in _config.Panels)
        {
            panel.Style = sourceStyle.Clone();
        }
        foreach (var win in _windows)
        {
            win.ApplyStyle();
        }
        SaveConfig();
    }

    public void SaveConfig() => _configService.Save(_config);

    public void ReloadAllPanels(AppConfig newConfig)
    {
        _config.RunOnStartup = newConfig.RunOnStartup;
        _config.DoubleClickDesktopToToggle = newConfig.DoubleClickDesktopToToggle;
        _config.MagneticSnapping = newConfig.MagneticSnapping;
        _config.SnapThreshold = newConfig.SnapThreshold;
        _config.PeekHotkey = newConfig.PeekHotkey;
        _config.ToggleAllHotkey = newConfig.ToggleAllHotkey;
        _config.ActivePageIndex = newConfig.ActivePageIndex;
        _config.PanelsHidden = newConfig.PanelsHidden;
        _config.Panels = newConfig.Panels;
        _config.Presets = newConfig.Presets;

        CloseAll();
        InitializePanels();
        SaveConfig();
    }

    public void CloseAll()
    {
        foreach (var win in _windows.ToList())
        {
            win.Close();
        }
        _windows.Clear();
    }

    public void Dispose()
    {
        CloseAll();
        _shellService.Dispose();
    }

    private FrameWindow SpawnPanel(PanelConfig panelConfig)
    {
        var win = new FrameWindow(
            panelConfig,
            _shellService,
            _searchService,
            _dragDropService,
            _virtualDesktopService,
            _presetService,
            SnapPosition,
            ApplyStyleToAll,
            DeletePanel,
            SaveConfig);

        _windows.Add(win);
        if (!_config.PanelsHidden)
        {
            win.Activate();
        }
        return win;
    }
}

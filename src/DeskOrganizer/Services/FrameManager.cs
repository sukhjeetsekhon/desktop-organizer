using DeskOrganizer.Models;
using DeskOrganizer.Views;

namespace DeskOrganizer.Services;

/// <summary>
/// Manages the lifecycle of all open desktop panel windows, persistence, and global visibility.
/// </summary>
public sealed class FrameManager : IDisposable
{
    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly ShellService _shellService = new();
    private readonly List<FrameWindow> _windows = [];

    public FrameManager(ConfigService configService, AppConfig config)
    {
        _configService = configService;
        _config = config;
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

    public void ToggleAllPanels()
    {
        _config.PanelsHidden = !_config.PanelsHidden;
        foreach (var win in _windows)
        {
            if (_config.PanelsHidden)
            {
                win.AppWindow.Hide();
            }
            else
            {
                win.AppWindow.Show();
            }
        }
        SaveConfig();
    }

    public void SetPeek(bool peek)
    {
        foreach (var win in _windows)
        {
            win.SetPeek(peek);
        }
    }

    public void SaveConfig() => _configService.Save(_config);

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
        var win = new FrameWindow(panelConfig, _shellService, SaveConfig);
        _windows.Add(win);
        if (!_config.PanelsHidden)
        {
            win.Activate();
        }
        return win;
    }
}

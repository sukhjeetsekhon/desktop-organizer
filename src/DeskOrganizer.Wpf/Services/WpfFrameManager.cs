using System.IO;
using DeskOrganizer.Models;
using DeskOrganizer.Views;

namespace DeskOrganizer.Services;

public sealed class WpfFrameManager
{
    private readonly ConfigService _cfgService;
    private readonly AppConfig _config;
    private readonly WpfShellService _shell = new();
    private readonly WpfSearchService _search = new();
    private readonly WpfModel3DService _model3d = new();
    private readonly VirtualDesktopService _vd = new();
    private readonly PresetService _presets;
    private readonly List<FrameWindow> _windows = [];
    private bool _peeking;

    public WpfFrameManager(ConfigService cfgService, AppConfig config)
    {
        _cfgService = cfgService; _config = config;
        _presets = new PresetService(_config, SaveConfig);
    }

    public void InitializePanels()
    {
        foreach (var p in _config.Panels.Where(x => x.PageIndex == _config.ActivePageIndex))
            Spawn(p);
    }

    public FrameWindow CreateNewPanel(string title = "New Panel")
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var p = new PanelConfig
        {
            Title = title, X = 100 + _windows.Count * 30, Y = 100 + _windows.Count * 30, PageIndex = _config.ActivePageIndex,
            Tabs = [new TabConfig { Title = "Desktop", TabType = TabType.FolderPortal, FolderPath = desktop }]
        };
        _config.PanelsHidden = false; _config.Panels.Add(p); SaveConfig();
        return Spawn(p);
    }

    public void DeletePanel(FrameWindow w) { _windows.Remove(w); _config.Panels.Remove(w.Config); SaveConfig(); w.Close(); }

    public void SwitchPage(int delta)
    {
        var next = Math.Max(0, _config.ActivePageIndex + delta);
        if (next == _config.ActivePageIndex) return;
        _config.ActivePageIndex = next;
        CloseAll(); InitializePanels(); SaveConfig();
    }

    public void ToggleAll()
    {
        _config.PanelsHidden = !_config.PanelsHidden;
        foreach (var w in _windows) { if (_config.PanelsHidden) w.Hide(); else w.Show(); }
        SaveConfig();
    }

    public void TogglePeek()
    {
        _peeking = !_peeking;
        foreach (var w in _windows)
        {
            if (_peeking && _config.PanelsHidden) w.Show();
            else if (!_peeking && _config.PanelsHidden) w.Hide();
            w.SetPeek(_peeking);
        }
    }

    public void ApplyStyleToAll(PanelStyleConfig st)
    {
        foreach (var p in _config.Panels) p.Style = st.Clone();
        foreach (var w in _windows) w.ApplyStyle();
        SaveConfig();
    }

    public void ReloadAll(AppConfig nc)
    {
        _config.RunOnStartup = nc.RunOnStartup; _config.DoubleClickDesktopToToggle = nc.DoubleClickDesktopToToggle;
        _config.MagneticSnapping = nc.MagneticSnapping; _config.SnapThreshold = nc.SnapThreshold;
        _config.ActivePageIndex = nc.ActivePageIndex; _config.PanelsHidden = nc.PanelsHidden;
        _config.Panels = nc.Panels; _config.Presets = nc.Presets;
        CloseAll(); InitializePanels(); SaveConfig();
    }

    private (double, double) Snap(FrameWindow m, double x, double y)
    {
        if (!_config.MagneticSnapping) return (x, y);
        var th = _config.SnapThreshold; double sx = x, sy = y;
        foreach (var o in _windows)
        {
            if (ReferenceEquals(o, m)) continue;
            if (Math.Abs(x - (o.Left + o.Width)) <= th) sx = o.Left + o.Width;
            else if (Math.Abs((x + m.Width) - o.Left) <= th) sx = o.Left - m.Width;
            else if (Math.Abs(x - o.Left) <= th) sx = o.Left;
            if (Math.Abs(y - (o.Top + o.Height)) <= th) sy = o.Top + o.Height;
            else if (Math.Abs((y + m.Height) - o.Top) <= th) sy = o.Top - m.Height;
            else if (Math.Abs(y - o.Top) <= th) sy = o.Top;
        }
        return (sx, sy);
    }

    public void SaveConfig() => _cfgService.Save(_config);
    public void CloseAll() { foreach (var w in _windows.ToList()) w.Close(); _windows.Clear(); }

    private FrameWindow Spawn(PanelConfig p)
    {
        var w = new FrameWindow(p, _shell, _search, _model3d, _presets, _vd, Snap, ApplyStyleToAll, DeletePanel, SaveConfig);
        _windows.Add(w);
        if (!_config.PanelsHidden) w.Show();
        return w;
    }
}

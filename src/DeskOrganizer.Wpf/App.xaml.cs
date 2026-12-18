using System.IO;
using System.Windows;
using DeskOrganizer.Services;
using DeskOrganizer.Views;
using Forms = System.Windows.Forms;

namespace DeskOrganizer;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private WpfFrameManager? _frames;
    private DesktopHookService? _hooks;
    private SettingsWindow? _settings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(true, "DeskOrganizer_SingleInstance_Mutex", out var created);
        if (!created) { Shutdown(); return; }

        DispatcherUnhandledException += (_, ex) =>
        {
            try
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskOrganizer");
                Directory.CreateDirectory(d);
                File.AppendAllText(Path.Combine(d, "crash.log"), $"[{DateTime.Now:O}] [WPF] {ex.Exception}\n\n");
            }
            catch { }
        };

        var cfgService = new ConfigService();
        var config = cfgService.Load();
        var startup = new StartupService();
        startup.SetEnabled(config.RunOnStartup);

        _frames = new WpfFrameManager(cfgService, config);
        _frames.InitializePanels();

        _hooks = new DesktopHookService(
            () => Dispatcher.Invoke(() => _frames.ToggleAll()),
            () => Dispatcher.Invoke(() => _frames.TogglePeek()),
            delta => Dispatcher.Invoke(() => _frames.SwitchPage(delta)),
            () => config.DoubleClickDesktopToToggle);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("New Desktop Panel", null, (_, _) => _frames.CreateNewPanel());
        menu.Items.Add("Show / Hide All Panels", null, (_, _) => _frames.ToggleAll());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Previous Desktop Page", null, (_, _) => _frames.SwitchPage(-1));
        menu.Items.Add("Next Desktop Page", null, (_, _) => _frames.SwitchPage(1));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Settings...", null, (_, _) =>
        {
            if (_settings is null)
            {
                _settings = new SettingsWindow(config, startup, _frames, cfgService.ConfigPath, () => cfgService.Save(config));
                _settings.Closed += (_, _) => _settings = null;
            }
            _settings.Show(); _settings.Activate();
        });
        var startupItem = new Forms.ToolStripMenuItem("Run on Windows Startup") { Checked = startup.IsEnabled(), CheckOnClick = true };
        startupItem.Click += (_, _) => { startup.SetEnabled(startupItem.Checked); config.RunOnStartup = startupItem.Checked; cfgService.Save(config); };
        menu.Items.Add(startupItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit DeskOrganizer", null, (_, _) =>
        {
            _hooks?.Dispose();
            if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
            _frames?.CloseAll();
            _mutex?.ReleaseMutex(); _mutex?.Dispose();
            Shutdown();
        });

        _tray = new Forms.NotifyIcon
        {
            Text = "DeskOrganizer",
            Icon = File.Exists(iconPath) ? new System.Drawing.Icon(iconPath) : System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, me) => { if (me.Button == Forms.MouseButtons.Left) _frames.ToggleAll(); };
    }
}

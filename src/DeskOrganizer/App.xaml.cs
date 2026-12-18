using DeskOrganizer.Services;
using DeskOrganizer.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DeskOrganizer;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;

    private ConfigService? _configService;
    private StartupService? _startupService;
    private FrameManager? _frameManager;
    private DesktopHookService? _hookService;
    private TrayIconHost? _trayIconHost;
    private SettingsWindow? _settingsWindow;

    public App()
    {
        InitializeComponent();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject?.ToString() ?? "null");
        UnhandledException += (_, e) => LogCrash("WinUI", $"{e.Message}\n{e.Exception}");
    }

    private static void LogCrash(string source, string detail)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DeskOrganizer");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "crash.log"),
                $"[{DateTime.Now:O}] [{source}] {detail}\n\n");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, "DeskOrganizer_SingleInstance_Mutex", out var createdNew);
        if (!createdNew)
        {
            Exit();
            return;
        }

        _configService = new ConfigService();
        var config = _configService.Load();

        _startupService = new StartupService();
        _startupService.SetEnabled(config.RunOnStartup);

        _frameManager = new FrameManager(_configService, config);
        _frameManager.InitializePanels();

        var uiQueue = DispatcherQueue.GetForCurrentThread();
        _hookService = new DesktopHookService(
            onToggleAll: () => uiQueue.TryEnqueue(() => _frameManager.ToggleAllPanels()),
            onPeekToggle: () => uiQueue.TryEnqueue(() => _frameManager.TogglePeek()),
            onSwitchPage: delta => uiQueue.TryEnqueue(() => _frameManager.SwitchPage(delta)),
            isDoubleClickEnabled: () => config.DoubleClickDesktopToToggle);

        _trayIconHost = new TrayIconHost(
            onNewPanel: () => _frameManager.CreateNewPanel(),
            onTogglePanels: () => _frameManager.ToggleAllPanels(),
            onSwitchPage: delta => _frameManager.SwitchPage(delta),
            onOpenSettings: () =>
            {
                if (_settingsWindow is null)
                {
                    _settingsWindow = new SettingsWindow(
                        config,
                        _startupService,
                        _frameManager,
                        _configService.ConfigPath,
                        () => _configService.Save(config));
                    _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                }
                _settingsWindow.Activate();
            },
            isStartupEnabled: () => _startupService.IsEnabled(),
            onToggleStartup: enabled =>
            {
                _startupService.SetEnabled(enabled);
                config.RunOnStartup = enabled;
                _configService.Save(config);
            },
            onExit: () =>
            {
                _hookService?.Dispose();
                _trayIconHost?.Dispose();
                _frameManager?.Dispose();
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
                Exit();
            });
    }
}

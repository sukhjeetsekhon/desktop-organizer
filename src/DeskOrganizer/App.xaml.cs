using DeskOrganizer.Services;
using DeskOrganizer.Views;
using Microsoft.UI.Xaml;

namespace DeskOrganizer;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;

    private ConfigService? _configService;
    private StartupService? _startupService;
    private FrameManager? _frameManager;
    private TrayIconHost? _trayIconHost;

    public App()
    {
        InitializeComponent();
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
        // Sync Windows Run-on-Startup registry entry with config on launch
        _startupService.SetEnabled(config.RunOnStartup);

        _frameManager = new FrameManager(_configService, config);
        _frameManager.InitializePanels();

        _trayIconHost = new TrayIconHost(
            onNewPanel: () => _frameManager.CreateNewPanel(),
            onTogglePanels: () => _frameManager.ToggleAllPanels(),
            isStartupEnabled: () => _startupService.IsEnabled(),
            onToggleStartup: enabled =>
            {
                _startupService.SetEnabled(enabled);
                config.RunOnStartup = enabled;
                _configService.Save(config);
            },
            onExit: () =>
            {
                _trayIconHost?.Dispose();
                _frameManager?.CloseAll();
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
                Exit();
            });
    }
}

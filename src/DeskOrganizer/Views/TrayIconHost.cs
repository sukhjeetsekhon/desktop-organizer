using H.NotifyIcon;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DeskOrganizer.Views;

/// <summary>
/// Hosts the Windows system tray icon and context menu for DeskOrganizer.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    private readonly TaskbarIcon _trayIcon;
    private readonly Action _onNewPanel;
    private readonly Action _onTogglePanels;
    private readonly Action<int> _onSwitchPage;
    private readonly Action _onOpenSettings;
    private readonly Func<bool> _isStartupEnabled;
    private readonly Action<bool> _onToggleStartup;
    private readonly Action _onExit;

    public TrayIconHost(
        Action onNewPanel,
        Action onTogglePanels,
        Action<int> onSwitchPage,
        Action onOpenSettings,
        Func<bool> isStartupEnabled,
        Action<bool> onToggleStartup,
        Action onExit)
    {
        _onNewPanel = onNewPanel;
        _onTogglePanels = onTogglePanels;
        _onSwitchPage = onSwitchPage;
        _onOpenSettings = onOpenSettings;
        _isStartupEnabled = isStartupEnabled;
        _onToggleStartup = onToggleStartup;
        _onExit = onExit;

        var leftClickCmd = new XamlUICommand();
        leftClickCmd.ExecuteRequested += (_, _) => _onTogglePanels();

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        BitmapImage? iconSource = File.Exists(iconPath)
            ? new BitmapImage(new Uri(iconPath))
            : null;

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "DeskOrganizer",
            IconSource = iconSource,
            ContextMenuMode = ContextMenuMode.SecondWindow,
            LeftClickCommand = leftClickCmd,
            ContextFlyout = BuildMenu()
        };

        _trayIcon.ForceCreate();
    }

    private MenuFlyout BuildMenu()
    {
        var menu = new MenuFlyout();

        var newPanelItem = new MenuFlyoutItem { Text = "New Desktop Panel" };
        newPanelItem.Click += (_, _) => _onNewPanel();

        var toggleItem = new MenuFlyoutItem { Text = "Show / Hide All Panels" };
        toggleItem.Click += (_, _) => _onTogglePanels();

        var prevPageItem = new MenuFlyoutItem { Text = "Previous Desktop Page" };
        prevPageItem.Click += (_, _) => _onSwitchPage(-1);

        var nextPageItem = new MenuFlyoutItem { Text = "Next Desktop Page" };
        nextPageItem.Click += (_, _) => _onSwitchPage(1);

        var settingsItem = new MenuFlyoutItem { Text = "Settings..." };
        settingsItem.Click += (_, _) => _onOpenSettings();

        var startupItem = new ToggleMenuFlyoutItem
        {
            Text = "Run on Windows Startup",
            IsChecked = _isStartupEnabled()
        };
        startupItem.Click += (_, _) => _onToggleStartup(startupItem.IsChecked);

        var exitItem = new MenuFlyoutItem { Text = "Exit DeskOrganizer" };
        exitItem.Click += (_, _) => _onExit();

        menu.Items.Add(newPanelItem);
        menu.Items.Add(toggleItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(prevPageItem);
        menu.Items.Add(nextPageItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(exitItem);

        return menu;
    }

    public void Dispose()
    {
        _trayIcon.Dispose();
    }
}

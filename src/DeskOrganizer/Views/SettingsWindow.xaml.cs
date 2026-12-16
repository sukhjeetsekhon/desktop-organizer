using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace DeskOrganizer.Views;

/// <summary>
/// Global application settings window for startup, desktop hooks, snapping, and Desktop Pages.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly StartupService _startupService;
    private readonly FrameManager _frameManager;
    private readonly Action _saveConfig;
    private bool _isLoading;

    public SettingsWindow(
        AppConfig config,
        StartupService startupService,
        FrameManager frameManager,
        string configPath,
        Action saveConfig)
    {
        _config = config;
        _startupService = startupService;
        _frameManager = frameManager;
        _saveConfig = saveConfig;

        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(540, 560));

        _isLoading = true;
        SnapThresholdSlider.Maximum = 24;
        SnapThresholdSlider.Minimum = 4;
        StartupToggle.IsOn = _startupService.IsEnabled();
        DoubleClickToggle.IsOn = _config.DoubleClickDesktopToToggle;
        SnapToggle.IsOn = _config.MagneticSnapping;
        SnapThresholdSlider.Value = _config.SnapThreshold;
        ConfigPathText.Text = configPath;
        UpdatePageLabel();
        _isLoading = false;
    }

    private void UpdatePageLabel()
    {
        PageLabel.Text = $"Page {_config.ActivePageIndex + 1}";
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _config.RunOnStartup = StartupToggle.IsOn;
        _startupService.SetEnabled(_config.RunOnStartup);
        _config.DoubleClickDesktopToToggle = DoubleClickToggle.IsOn;
        _config.MagneticSnapping = SnapToggle.IsOn;
        _saveConfig();
    }

    private void SnapSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isLoading) return;
        _config.SnapThreshold = SnapThresholdSlider.Value;
        _saveConfig();
    }

    private void PrevPage_Click(object sender, RoutedEventArgs e)
    {
        _frameManager.SwitchPage(-1);
        UpdatePageLabel();
    }

    private void NextPage_Click(object sender, RoutedEventArgs e)
    {
        _frameManager.SwitchPage(1);
        UpdatePageLabel();
    }
}

using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace DeskOrganizer.Views;

/// <summary>
/// Global application settings window for startup, desktop hooks, snapping, Desktop Pages,
/// JSON export/import, and resetting settings to defaults.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly StartupService _startupService;
    private readonly FrameManager _frameManager;
    private readonly Action _saveConfig;
    private readonly IntPtr _hwnd;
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
        _hwnd = WindowNative.GetWindowHandle(this);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(560, 640));

        LoadFromConfig(configPath);
    }

    private void LoadFromConfig(string? configPath = null)
    {
        _isLoading = true;
        SnapThresholdSlider.Maximum = 24;
        SnapThresholdSlider.Minimum = 4;
        SnapThresholdBox.Maximum = 24;
        SnapThresholdBox.Minimum = 4;

        StartupToggle.IsOn = _startupService.IsEnabled();
        DoubleClickToggle.IsOn = _config.DoubleClickDesktopToToggle;
        SnapToggle.IsOn = _config.MagneticSnapping;
        var clamped = Math.Clamp(_config.SnapThreshold, 4, 24);
        SnapThresholdSlider.Value = clamped;
        SnapThresholdBox.Value = clamped;
        if (configPath is not null) ConfigPathText.Text = configPath;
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
        _isLoading = true;
        SnapThresholdBox.Value = Math.Round(SnapThresholdSlider.Value, 0);
        _isLoading = false;
        _config.SnapThreshold = SnapThresholdSlider.Value;
        _saveConfig();
    }

    private void SnapNumberBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isLoading) return;
        _isLoading = true;
        if (double.IsNaN(args.NewValue))
        {
            sender.Value = sender.Minimum;
        }
        var clamped = Math.Clamp(SnapThresholdBox.Value, 4, 24);
        SnapThresholdSlider.Value = clamped;
        _isLoading = false;
        _config.SnapThreshold = clamped;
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

    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _hwnd);
        picker.SuggestedFileName = "DeskOrganizer_backup";
        picker.FileTypeChoices.Add("JSON File", [".json"]);

        var file = await picker.PickSaveFileAsync();
        if (file is not null)
        {
            ConfigService.ExportConfig(_config, file.Path);
        }
    }

    private async void ImportAll_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _hwnd);
        picker.FileTypeFilter.Add(".json");

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var imported = ConfigService.ImportConfig(file.Path);
        if (imported is null) return;

        _frameManager.ReloadAllPanels(imported);
        _startupService.SetEnabled(_config.RunOnStartup);
        LoadFromConfig();
    }

    private void ResetGlobal_Click(object sender, RoutedEventArgs e)
    {
        var defaults = new AppConfig();
        _config.RunOnStartup = defaults.RunOnStartup;
        _config.DoubleClickDesktopToToggle = defaults.DoubleClickDesktopToToggle;
        _config.MagneticSnapping = defaults.MagneticSnapping;
        _config.SnapThreshold = defaults.SnapThreshold;
        _config.PeekHotkey = defaults.PeekHotkey;
        _config.ToggleAllHotkey = defaults.ToggleAllHotkey;
        _startupService.SetEnabled(_config.RunOnStartup);
        _saveConfig();
        LoadFromConfig();
    }

    private async void FactoryReset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Factory Reset Everything?",
            Content = "This will reset all global settings, panels, and custom presets back to initial defaults.",
            PrimaryButtonText = "Reset Everything",
            CloseButtonText = "Cancel",
            XamlRoot = RootStack.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var defaults = ConfigService.CreateDefaultConfig();
            _frameManager.ReloadAllPanels(defaults);
            _startupService.SetEnabled(_config.RunOnStartup);
            LoadFromConfig();
        }
    }
}

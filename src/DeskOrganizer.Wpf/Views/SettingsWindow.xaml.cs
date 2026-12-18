using System.Windows;
using System.Windows.Controls;
using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Forms = System.Windows.Forms;
using MsgBox = System.Windows.MessageBox;

namespace DeskOrganizer.Views;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly StartupService _startup;
    private readonly WpfFrameManager _frames;
    private readonly Action _save;
    private bool _loading;

    public SettingsWindow(AppConfig config, StartupService startup, WpfFrameManager frames, string configPath, Action save)
    {
        _config = config; _startup = startup; _frames = frames; _save = save;
        InitializeComponent();
        CfgPathTxt.Text = configPath;
        LoadUi();
    }

    private void LoadUi()
    {
        _loading = true;
        StartupCb.IsChecked = _startup.IsEnabled();
        DblClickCb.IsChecked = _config.DoubleClickDesktopToToggle;
        SnapCb.IsChecked = _config.MagneticSnapping;
        SnapSlider.Value = Math.Clamp(_config.SnapThreshold, 4, 24);
        SnapBox.Text = ((int)SnapSlider.Value).ToString();
        PageTxt.Text = $"Page {_config.ActivePageIndex + 1}";
        _loading = false;
    }

    private void Save_Click(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _config.RunOnStartup = StartupCb.IsChecked == true;
        _startup.SetEnabled(_config.RunOnStartup);
        _config.DoubleClickDesktopToToggle = DblClickCb.IsChecked == true;
        _config.MagneticSnapping = SnapCb.IsChecked == true;
        _save();
    }

    private void SnapSlider_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _loading = true; SnapBox.Text = ((int)SnapSlider.Value).ToString(); _loading = false;
        _config.SnapThreshold = SnapSlider.Value; _save();
    }

    private void SnapBox_Changed(object s, TextChangedEventArgs e)
    {
        if (_loading) return;
        var v = double.TryParse(SnapBox.Text, out var p) ? Math.Clamp(p, 4, 24) : 4;
        _loading = true; SnapSlider.Value = v; _loading = false;
        _config.SnapThreshold = v; _save();
    }

    private void PrevPage_Click(object s, RoutedEventArgs e) { _frames.SwitchPage(-1); PageTxt.Text = $"Page {_config.ActivePageIndex + 1}"; }
    private void NextPage_Click(object s, RoutedEventArgs e) { _frames.SwitchPage(1); PageTxt.Text = $"Page {_config.ActivePageIndex + 1}"; }

    private void Export_Click(object s, RoutedEventArgs e)
    {
        using var dlg = new Forms.SaveFileDialog { Filter = "JSON|*.json", FileName = "DeskOrganizer_backup.json" };
        if (dlg.ShowDialog() == Forms.DialogResult.OK) ConfigService.ExportConfig(_config, dlg.FileName);
    }

    private void Import_Click(object s, RoutedEventArgs e)
    {
        using var dlg = new Forms.OpenFileDialog { Filter = "JSON|*.json" };
        if (dlg.ShowDialog() != Forms.DialogResult.OK) return;
        var imp = ConfigService.ImportConfig(dlg.FileName);
        if (imp is not null) { _frames.ReloadAll(imp); _startup.SetEnabled(_config.RunOnStartup); LoadUi(); }
    }

    private void ResetGlobal_Click(object s, RoutedEventArgs e)
    {
        var d = new AppConfig();
        _config.RunOnStartup = d.RunOnStartup; _config.DoubleClickDesktopToToggle = d.DoubleClickDesktopToToggle;
        _config.MagneticSnapping = d.MagneticSnapping; _config.SnapThreshold = d.SnapThreshold;
        _startup.SetEnabled(_config.RunOnStartup); _save(); LoadUi();
    }

    private void FactoryReset_Click(object s, RoutedEventArgs e)
    {
        if (MsgBox.Show("Reset all settings, panels, and presets to defaults?", "Factory Reset", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            _frames.ReloadAll(ConfigService.CreateDefaultConfig());
            _startup.SetEnabled(_config.RunOnStartup);
            LoadUi();
        }
    }
}

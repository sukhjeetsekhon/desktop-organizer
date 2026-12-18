using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Forms = System.Windows.Forms;
using Brushes = System.Windows.Media.Brushes;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskOrganizer.Views;

/// <summary>
/// Fast, uncropped WPF per-panel customization window with Slider + clear numeric TextBox + stepper buttons,
/// color pickers, presets, JSON export/import, text outline, tab strip styling, and reset.
/// </summary>
public partial class PanelSettingsWindow : Window
{
    private readonly PanelConfig _config;
    private readonly PresetService _presets;
    private readonly Action _onStyleChanged;
    private readonly Action _onItemsChanged;
    private readonly Action _onBehaviorChanged;
    private readonly Action<PanelStyleConfig> _onApplyAll;
    private readonly Action _onDelete;
    private bool _loading;

    public PanelSettingsWindow(
        PanelConfig config, PresetService presets,
        Action onStyleChanged, Action onItemsChanged, Action onBehaviorChanged,
        Action<PanelStyleConfig> onApplyAll, Action onDelete)
    {
        _config = config; _presets = presets;
        _onStyleChanged = onStyleChanged; _onItemsChanged = onItemsChanged;
        _onBehaviorChanged = onBehaviorChanged; _onApplyAll = onApplyAll; _onDelete = onDelete;
        InitializeComponent();
        BuildUi();
    }

    public void RefreshFromConfig() => BuildUi();

    private void BuildUi()
    {
        _loading = true;
        RootPanel.Children.Clear();
        var s = _config.Style;

        AddHeader("General");
        AddTextRow("Panel Title", _config.Title, v => { _config.Title = v; _onStyleChanged(); });
        AddToggle("Lock Position & Size", _config.IsLocked, v => { _config.IsLocked = v; _onBehaviorChanged(); });
        AddToggle("Keep Above Windows", _config.BringToFront, v => { _config.BringToFront = v; _onBehaviorChanged(); });
        AddToggle("Roll Up on Hover", _config.RollUpOnHover, v => { _config.RollUpOnHover = v; _onBehaviorChanged(); });
        AddToggle("Open Subfolders Inside Tab", _config.SubfolderNavMode == SubfolderNavMode.NavigateInTab,
            v => { _config.SubfolderNavMode = v ? SubfolderNavMode.NavigateInTab : SubfolderNavMode.OpenInExplorer; _onBehaviorChanged(); });
        AddToggle("Keep Forward History at Root", _config.KeepForwardHistoryAtRoot, v => { _config.KeepForwardHistoryAtRoot = v; _onBehaviorChanged(); });
        AddToggle("Show File / Media / 3D Preview", _config.ShowFilePreview, v => { _config.ShowFilePreview = v; _onBehaviorChanged(); });

        AddSeparator();
        AddHeader("Presets & JSON");
        var presetRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pCombo = new WpfComboBox { ItemsSource = _presets.Presets, DisplayMemberPath = "Name", SelectedIndex = _presets.Presets.Count > 0 ? 0 : -1, Margin = new Thickness(0, 0, 6, 0) };
        var pApply = MakeBtn("Apply", () =>
        {
            if (pCombo.SelectedItem is StylePreset p) { _config.Style = p.Style.Clone(); BuildUi(); _onStyleChanged(); _onItemsChanged(); }
        });
        Grid.SetColumn(pApply, 1); presetRow.Children.Add(pCombo); presetRow.Children.Add(pApply);
        RootPanel.Children.Add(presetRow);

        var saveRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        saveRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        saveRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pName = new WpfTextBox { Margin = new Thickness(0, 0, 6, 0), Background = new SolidColorBrush(MediaColor.FromRgb(40, 40, 48)), Foreground = Brushes.White, Padding = new Thickness(6, 3, 6, 3) };
        var pSave = MakeBtn("Save Preset", () => { if (!string.IsNullOrWhiteSpace(pName.Text)) { _presets.SavePreset(pName.Text, _config.Style); BuildUi(); } });
        Grid.SetColumn(pSave, 1); saveRow.Children.Add(pName); saveRow.Children.Add(pSave);
        RootPanel.Children.Add(saveRow);

        AddFullBtn("Apply This Style to All Panels", () => _onApplyAll(_config.Style));
        var ioRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        ioRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ioRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var exp = MakeBtn("Export Style JSON...", () =>
        {
            using var dlg = new Forms.SaveFileDialog { Filter = "JSON|*.json", FileName = $"{_config.Title}_style.json" };
            if (dlg.ShowDialog() == Forms.DialogResult.OK) ConfigService.ExportPanelStyle(_config.Style, dlg.FileName);
        });
        exp.Margin = new Thickness(0, 0, 3, 0);
        var imp = MakeBtn("Import Style JSON...", () =>
        {
            using var dlg = new Forms.OpenFileDialog { Filter = "JSON|*.json" };
            if (dlg.ShowDialog() != Forms.DialogResult.OK) return;
            var st = ConfigService.ImportPanelStyle(dlg.FileName);
            if (st is not null) { _config.Style = st; BuildUi(); _onStyleChanged(); _onItemsChanged(); }
        });
        imp.Margin = new Thickness(3, 0, 0, 0); Grid.SetColumn(imp, 1);
        ioRow.Children.Add(exp); ioRow.Children.Add(imp);
        RootPanel.Children.Add(ioRow);
        AddFullBtn("Reset Panel Style to Default", () => { _config.Style = new PanelStyleConfig(); BuildUi(); _onStyleChanged(); _onItemsChanged(); });

        AddSeparator();
        AddHeader("Infill, Header & Title");
        AddColorRow("Infill Color", s.InfillColor, v => { s.InfillColor = v; _onStyleChanged(); });
        AddSliderRow("Infill Opacity", s.InfillOpacity, 0, 1, 0.02, v => { s.InfillOpacity = v; _onStyleChanged(); });
        AddColorRow("Header Color", s.HeaderColor, v => { s.HeaderColor = v; _onStyleChanged(); });
        AddSliderRow("Header Opacity", s.HeaderOpacity, 0, 1, 0.02, v => { s.HeaderOpacity = v; _onStyleChanged(); });
        AddColorRow("Panel Title Color", s.TitleColor, v => { s.TitleColor = v; _onStyleChanged(); });
        AddEnumRow("Title Alignment", s.TitleAlignment, v => { s.TitleAlignment = v; _onStyleChanged(); });

        AddSeparator();
        AddHeader("Tab Strip (Folder Header)");
        AddColorRow("Tab Strip Color", s.TabStripColor, v => { s.TabStripColor = v; _onStyleChanged(); });
        AddSliderRow("Tab Strip Opacity", s.TabStripOpacity, 0, 1, 0.02, v => { s.TabStripOpacity = v; _onStyleChanged(); });
        AddColorRow("Active Tab Highlight", s.ActiveTabColor, v => { s.ActiveTabColor = v; _onStyleChanged(); });
        AddColorRow("Tab Text Color", s.TabTextColor, v => { s.TabTextColor = v; _onStyleChanged(); });

        AddSeparator();
        AddHeader("Custom Background Image");
        var bgRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pickBg = MakeBtn("Choose Image...", () =>
        {
            using var dlg = new Forms.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp" };
            if (dlg.ShowDialog() == Forms.DialogResult.OK) { s.BackgroundImagePath = dlg.FileName; _onStyleChanged(); }
        });
        pickBg.Margin = new Thickness(0, 0, 6, 0);
        var clrBg = MakeBtn("Clear", () => { s.BackgroundImagePath = null; _onStyleChanged(); });
        Grid.SetColumn(clrBg, 1); bgRow.Children.Add(pickBg); bgRow.Children.Add(clrBg);
        RootPanel.Children.Add(bgRow);
        AddEnumRow("Image Stretch", s.ImageStretch, v => { s.ImageStretch = v; _onStyleChanged(); });
        AddSliderRow("Image Opacity", s.ImageOpacity, 0, 1, 0.02, v => { s.ImageOpacity = v; _onStyleChanged(); });

        AddSeparator();
        AddHeader("Border & Shadow");
        AddColorRow("Border Color (#AARRGGBB)", s.BorderColor, v => { s.BorderColor = v; _onStyleChanged(); }, true);
        AddSliderRow("Border Thickness", s.BorderThickness, 0, 6, 0.5, v => { s.BorderThickness = v; _onStyleChanged(); });
        AddSliderRow("Corner Radius", s.CornerRadius, 0, 28, 1, v => { s.CornerRadius = v; _onStyleChanged(); });
        AddToggle("Enable Drop Shadow", s.ShadowEnabled, v => { s.ShadowEnabled = v; _onStyleChanged(); });
        AddColorRow("Shadow Color", s.ShadowColor, v => { s.ShadowColor = v; _onStyleChanged(); });
        AddSliderRow("Shadow Opacity", s.ShadowOpacity, 0, 1, 0.02, v => { s.ShadowOpacity = v; _onStyleChanged(); });
        AddSliderRow("Shadow Blur Radius", s.ShadowBlurRadius, 0, 48, 1, v => { s.ShadowBlurRadius = v; _onStyleChanged(); });
        AddSliderRow("Shadow Vertical Offset", s.ShadowOffsetY, -20, 24, 1, v => { s.ShadowOffsetY = v; _onStyleChanged(); });

        AddSeparator();
        AddHeader("Layout, Labels & Outline");
        AddEnumRow("Icon Arrangement", s.IconArrangement, v => { s.IconArrangement = v; _onItemsChanged(); });
        AddSliderRow("Icon Size", s.IconSize, 24, 96, 2, v => { s.IconSize = v; _onStyleChanged(); });
        AddSliderRow("Icon Opacity", s.IconOpacity, 0, 1, 0.05, v => { s.IconOpacity = v; _onStyleChanged(); });
        AddSliderRow("Label Font Size", s.FontSize, 9, 18, 0.5, v => { s.FontSize = v; _onStyleChanged(); });
        AddColorRow("Label Color", s.LabelColor, v => { s.LabelColor = v; _onStyleChanged(); });
        AddToggle("Text / Label Outline", s.TextOutlineEnabled, v => { s.TextOutlineEnabled = v; _onStyleChanged(); });
        AddColorRow("Outline Color", s.TextOutlineColor, v => { s.TextOutlineColor = v; _onStyleChanged(); });
        AddSliderRow("Outline Thickness", s.TextOutlineThickness, 0.5, 4, 0.5, v => { s.TextOutlineThickness = v; _onStyleChanged(); });
        AddToggle("Show File Extensions", s.ShowFileExtensions, v => { s.ShowFileExtensions = v; _onItemsChanged(); });
        AddToggle("Show Hidden Files", s.ShowHiddenFiles, v => { s.ShowHiddenFiles = v; _onItemsChanged(); });

        AddSeparator();
        var delBtn = MakeBtn("Delete This Panel", _onDelete);
        delBtn.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 113, 113));
        delBtn.Margin = new Thickness(0, 4, 0, 8);
        RootPanel.Children.Add(delBtn);

        _loading = false;
    }

    private void AddHeader(string text) => RootPanel.Children.Add(new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184)), Margin = new Thickness(0, 2, 0, 6) });
    private void AddSeparator() => RootPanel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(MediaColor.FromArgb(40, 255, 255, 255)), Margin = new Thickness(0, 10, 0, 8) });

    private void AddTextRow(string label, string value, Action<string> onChange)
    {
        RootPanel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2) });
        var tb = new WpfTextBox { Text = value, Background = new SolidColorBrush(MediaColor.FromRgb(40, 40, 48)), Foreground = Brushes.White, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 6) };
        tb.TextChanged += (_, _) => { if (!_loading) onChange(tb.Text); };
        RootPanel.Children.Add(tb);
    }

    private void AddToggle(string label, bool value, Action<bool> onChange)
    {
        var cb = new WpfCheckBox { Content = label, IsChecked = value, Foreground = Brushes.White, Margin = new Thickness(0, 2, 0, 4) };
        cb.Checked += (_, _) => { if (!_loading) onChange(true); };
        cb.Unchecked += (_, _) => { if (!_loading) onChange(false); };
        RootPanel.Children.Add(cb);
    }

    private void AddEnumRow<T>(string label, T value, Action<T> onChange) where T : struct, Enum
    {
        RootPanel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 2) });
        var cb = new WpfComboBox { ItemsSource = Enum.GetValues<T>(), SelectedItem = value, Margin = new Thickness(0, 0, 0, 6) };
        cb.SelectionChanged += (_, _) => { if (!_loading && cb.SelectedItem is T v) onChange(v); };
        RootPanel.Children.Add(cb);
    }

    private void AddSliderRow(string label, double value, double min, double max, double step, Action<double> onChange)
    {
        RootPanel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 2) });
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sl = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), SmallChange = step, LargeChange = step * 2, TickFrequency = step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var tb = new WpfTextBox { Text = Math.Round(sl.Value, 2).ToString(CultureInfo.InvariantCulture), Background = new SolidColorBrush(MediaColor.FromRgb(40, 40, 48)), Foreground = Brushes.White, Padding = new Thickness(4, 2, 4, 2), HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var stepPanel = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(4, 0, 0, 0) };
        var dec = MakeBtn("−", () => { sl.Value = Math.Clamp(sl.Value - step, min, max); }); dec.Padding = new Thickness(6, 1, 6, 1); dec.Margin = new Thickness(0, 0, 2, 0);
        var inc = MakeBtn("+", () => { sl.Value = Math.Clamp(sl.Value + step, min, max); }); inc.Padding = new Thickness(6, 1, 6, 1);
        stepPanel.Children.Add(dec); stepPanel.Children.Add(inc);

        bool sync = false;
        sl.ValueChanged += (_, _) =>
        {
            if (_loading || sync) return;
            sync = true; tb.Text = Math.Round(sl.Value, 2).ToString(CultureInfo.InvariantCulture); sync = false;
            onChange(sl.Value);
        };
        tb.TextChanged += (_, _) =>
        {
            if (_loading || sync) return;
            var v = string.IsNullOrWhiteSpace(tb.Text) ? min
                : double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, min, max) : sl.Value;
            sync = true; sl.Value = v; sync = false;
            onChange(v);
        };

        Grid.SetColumn(tb, 1); Grid.SetColumn(stepPanel, 2);
        g.Children.Add(sl); g.Children.Add(tb); g.Children.Add(stepPanel);
        RootPanel.Children.Add(g);
    }

    private void AddColorRow(string label, string hex, Action<string> onChange, bool includeAlpha = false)
    {
        RootPanel.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 2) });
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tb = new WpfTextBox { Text = hex, Background = new SolidColorBrush(MediaColor.FromRgb(40, 40, 48)), Foreground = Brushes.White, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 6, 0) };
        var swatch = new WpfButton { Width = 34, Height = 26, Background = new SolidColorBrush(ParseColor(hex)) };
        tb.TextChanged += (_, _) => { if (!_loading) { swatch.Background = new SolidColorBrush(ParseColor(tb.Text)); onChange(tb.Text); } };
        swatch.Click += (_, _) =>
        {
            var cur = ParseColor(tb.Text);
            using var dlg = new Forms.ColorDialog { Color = System.Drawing.Color.FromArgb(cur.A, cur.R, cur.G, cur.B), FullOpen = true };
            if (dlg.ShowDialog() == Forms.DialogResult.OK)
            {
                var c = dlg.Color;
                tb.Text = includeAlpha ? $"#{cur.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        };
        Grid.SetColumn(swatch, 1); g.Children.Add(tb); g.Children.Add(swatch);
        RootPanel.Children.Add(g);
    }

    private void AddFullBtn(string text, Action click) { var b = MakeBtn(text, click); b.Margin = new Thickness(0, 0, 0, 6); RootPanel.Children.Add(b); }

    private static WpfButton MakeBtn(string text, Action click)
    {
        var b = new WpfButton { Content = text, Padding = new Thickness(10, 4, 10, 4), Background = new SolidColorBrush(MediaColor.FromRgb(50, 50, 60)), Foreground = Brushes.White, BorderBrush = new SolidColorBrush(MediaColor.FromArgb(60, 255, 255, 255)), Cursor = System.Windows.Input.Cursors.Hand };
        b.Click += (_, _) => click();
        return b;
    }

    private static MediaColor ParseColor(string hex)
    {
        try
        {
            hex = (hex ?? "").TrimStart('#');
            if (hex.Length == 6) return MediaColor.FromRgb(Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
            if (hex.Length == 8) return MediaColor.FromArgb(Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16), Convert.ToByte(hex[6..8], 16));
        }
        catch { }
        return MediaColor.FromRgb(30, 30, 36);
    }
}

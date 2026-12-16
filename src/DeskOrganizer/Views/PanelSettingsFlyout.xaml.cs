using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace DeskOrganizer.Views;

/// <summary>
/// Live-preview per-panel customization drawer for colors, infill, border, shadow,
/// custom background image, layout, behavior, and presets.
/// </summary>
public sealed partial class PanelSettingsFlyout : UserControl
{
    private readonly PanelConfig _config;
    private readonly PresetService _presetService;
    private readonly IntPtr _ownerHwnd;
    private readonly Action _onAppearanceChanged;
    private readonly Action _onItemsChanged;
    private readonly Action _onBehaviorChanged;
    private readonly Action<PanelStyleConfig> _onApplyStyleToAll;
    private readonly Action _onDeletePanel;

    private bool _isLoading;

    public PanelSettingsFlyout(
        PanelConfig config,
        PresetService presetService,
        IntPtr ownerHwnd,
        Action onAppearanceChanged,
        Action onItemsChanged,
        Action onBehaviorChanged,
        Action<PanelStyleConfig> onApplyStyleToAll,
        Action onDeletePanel)
    {
        _config = config;
        _presetService = presetService;
        _ownerHwnd = ownerHwnd;
        _onAppearanceChanged = onAppearanceChanged;
        _onItemsChanged = onItemsChanged;
        _onBehaviorChanged = onBehaviorChanged;
        _onApplyStyleToAll = onApplyStyleToAll;
        _onDeletePanel = onDeletePanel;

        InitializeComponent();
        _isLoading = true;
        ConfigureSliderRanges();
        LoadFromConfig();
    }

    private void ConfigureSliderRanges()
    {
        InfillOpacitySlider.Maximum = 1; InfillOpacitySlider.Minimum = 0;
        HeaderOpacitySlider.Maximum = 1; HeaderOpacitySlider.Minimum = 0;
        ImageOpacitySlider.Maximum = 1; ImageOpacitySlider.Minimum = 0;
        BorderThicknessSlider.Maximum = 6; BorderThicknessSlider.Minimum = 0;
        CornerRadiusSlider.Maximum = 28; CornerRadiusSlider.Minimum = 0;
        ShadowOpacitySlider.Maximum = 1; ShadowOpacitySlider.Minimum = 0;
        ShadowBlurSlider.Maximum = 48; ShadowBlurSlider.Minimum = 0;
        ShadowOffsetYSlider.Maximum = 24; ShadowOffsetYSlider.Minimum = -20;
        IconSizeSlider.Maximum = 96; IconSizeSlider.Minimum = 24;
        FontSizeSlider.Maximum = 18; FontSizeSlider.Minimum = 9;
    }

    private void LoadFromConfig()
    {
        _isLoading = true;
        var s = _config.Style;

        TitleBox.Text = _config.Title;
        LockToggle.IsOn = _config.IsLocked;
        TopmostToggle.IsOn = _config.BringToFront;
        RollHoverToggle.IsOn = _config.RollUpOnHover;
        NavInTabToggle.IsOn = _config.SubfolderNavMode == SubfolderNavMode.NavigateInTab;

        PresetCombo.ItemsSource = _presetService.Presets;
        if (_presetService.Presets.Count > 0) PresetCombo.SelectedIndex = 0;

        BackdropCombo.SelectedIndex = s.BackdropMode switch
        {
            BackdropMode.Mica => 1,
            BackdropMode.Solid => 2,
            _ => 0
        };

        InfillColorBox.Text = s.InfillColor;
        InfillOpacitySlider.Value = s.InfillOpacity;
        HeaderColorBox.Text = s.HeaderColor;
        HeaderOpacitySlider.Value = s.HeaderOpacity;

        ImageStretchCombo.SelectedIndex = s.ImageStretch switch
        {
            BackgroundImageStretch.Uniform => 1,
            BackgroundImageStretch.Fill => 2,
            BackgroundImageStretch.None => 3,
            _ => 0
        };
        ImageOpacitySlider.Value = s.ImageOpacity;

        BorderColorBox.Text = s.BorderColor;
        BorderThicknessSlider.Value = s.BorderThickness;
        CornerRadiusSlider.Value = s.CornerRadius;

        ShadowToggle.IsOn = s.ShadowEnabled;
        ShadowColorBox.Text = s.ShadowColor;
        ShadowOpacitySlider.Value = s.ShadowOpacity;
        ShadowBlurSlider.Value = s.ShadowBlurRadius;
        ShadowOffsetYSlider.Value = s.ShadowOffsetY;

        IconSizeSlider.Value = s.IconSize;
        FontSizeSlider.Value = s.FontSize;
        LabelColorBox.Text = s.LabelColor;
        ShowExtToggle.IsOn = s.ShowFileExtensions;
        ShowHiddenToggle.IsOn = s.ShowHiddenFiles;

        UpdateColorSwatches();
        _isLoading = false;
    }

    private void UpdateColorSwatches()
    {
        var s = _config.Style;
        InfillColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.InfillColor));
        HeaderColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.HeaderColor));
        BorderColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.BorderColor));
        ShadowColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.ShadowColor));
        LabelColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.LabelColor));
    }

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        _config.Title = TitleBox.Text;
        _onAppearanceChanged();
    }

    private void Behavior_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _config.IsLocked = LockToggle.IsOn;
        _config.BringToFront = TopmostToggle.IsOn;
        _config.RollUpOnHover = RollHoverToggle.IsOn;
        _config.SubfolderNavMode = NavInTabToggle.IsOn
            ? SubfolderNavMode.NavigateInTab
            : SubfolderNavMode.OpenInExplorer;
        _onBehaviorChanged();
    }

    private void StyleCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        var s = _config.Style;
        if (BackdropCombo.SelectedItem is ComboBoxItem bItem && bItem.Tag is string bTag)
        {
            s.BackdropMode = Enum.Parse<BackdropMode>(bTag);
        }
        if (ImageStretchCombo.SelectedItem is ComboBoxItem iItem && iItem.Tag is string iTag)
        {
            s.ImageStretch = Enum.Parse<BackgroundImageStretch>(iTag);
        }
        _onAppearanceChanged();
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        var s = _config.Style;
        s.InfillColor = InfillColorBox.Text;
        s.HeaderColor = HeaderColorBox.Text;
        s.BorderColor = BorderColorBox.Text;
        s.ShadowColor = ShadowColorBox.Text;
        s.LabelColor = LabelColorBox.Text;
        UpdateColorSwatches();
        _onAppearanceChanged();
    }

    private void ColorPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string target) return;

        var currentHex = target switch
        {
            "Infill" => _config.Style.InfillColor,
            "Header" => _config.Style.HeaderColor,
            "Border" => _config.Style.BorderColor,
            "Shadow" => _config.Style.ShadowColor,
            "Label" => _config.Style.LabelColor,
            _ => "#FFFFFF"
        };

        var picker = new ColorPicker
        {
            Color = ParseColorSafe(currentHex),
            IsAlphaEnabled = target == "Border"
        };

        picker.ColorChanged += (_, args) =>
        {
            var c = args.NewColor;
            var hex = target == "Border"
                ? $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}"
                : $"#{c.R:X2}{c.G:X2}{c.B:X2}";

            switch (target)
            {
                case "Infill": InfillColorBox.Text = hex; break;
                case "Header": HeaderColorBox.Text = hex; break;
                case "Border": BorderColorBox.Text = hex; break;
                case "Shadow": ShadowColorBox.Text = hex; break;
                case "Label": LabelColorBox.Text = hex; break;
            }
        };

        var flyout = new Flyout { Content = picker };
        flyout.ShowAt(btn);
    }

    private void StyleSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isLoading) return;
        var s = _config.Style;
        s.InfillOpacity = InfillOpacitySlider.Value;
        s.HeaderOpacity = HeaderOpacitySlider.Value;
        s.ImageOpacity = ImageOpacitySlider.Value;
        s.BorderThickness = BorderThicknessSlider.Value;
        s.CornerRadius = CornerRadiusSlider.Value;
        s.ShadowOpacity = ShadowOpacitySlider.Value;
        s.ShadowBlurRadius = ShadowBlurSlider.Value;
        s.ShadowOffsetY = ShadowOffsetYSlider.Value;
        s.IconSize = Math.Max(16.0, IconSizeSlider.Value);
        s.FontSize = Math.Max(6.0, FontSizeSlider.Value);
        _onAppearanceChanged();
    }

    private void ShadowToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _config.Style.ShadowEnabled = ShadowToggle.IsOn;
        _onAppearanceChanged();
    }

    private void FileToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _config.Style.ShowFileExtensions = ShowExtToggle.IsOn;
        _config.Style.ShowHiddenFiles = ShowHiddenToggle.IsOn;
        _onItemsChanged();
    }

    private async void BrowseBgImage_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _ownerHwnd);
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".gif");
        picker.FileTypeFilter.Add(".webp");

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        _config.Style.BackgroundImagePath = file.Path;
        _onAppearanceChanged();
    }

    private void ClearBgImage_Click(object sender, RoutedEventArgs e)
    {
        _config.Style.BackgroundImagePath = null;
        _onAppearanceChanged();
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (PresetCombo.SelectedItem is not StylePreset preset) return;
        _config.Style = preset.Style.Clone();
        LoadFromConfig();
        _onAppearanceChanged();
        _onItemsChanged();
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NewPresetNameBox.Text)) return;
        _presetService.SavePreset(NewPresetNameBox.Text, _config.Style);
        PresetCombo.ItemsSource = null;
        PresetCombo.ItemsSource = _presetService.Presets;
        NewPresetNameBox.Text = string.Empty;
    }

    private void ApplyAll_Click(object sender, RoutedEventArgs e) => _onApplyStyleToAll(_config.Style);

    private void DeletePanel_Click(object sender, RoutedEventArgs e) => _onDeletePanel();

    private static Color ParseColorSafe(string hex)
    {
        try
        {
            hex = hex.TrimStart('#');
            if (hex.Length == 6)
            {
                return Color.FromArgb(255,
                    Convert.ToByte(hex[..2], 16),
                    Convert.ToByte(hex[2..4], 16),
                    Convert.ToByte(hex[4..6], 16));
            }
            if (hex.Length == 8)
            {
                return Color.FromArgb(
                    Convert.ToByte(hex[..2], 16),
                    Convert.ToByte(hex[2..4], 16),
                    Convert.ToByte(hex[4..6], 16),
                    Convert.ToByte(hex[6..8], 16));
            }
        }
        catch
        {
            // Fallback
        }
        return Color.FromArgb(255, 30, 30, 36);
    }
}

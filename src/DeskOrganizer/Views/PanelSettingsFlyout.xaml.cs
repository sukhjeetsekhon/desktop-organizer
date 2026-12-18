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
/// custom background image, layout, behavior, presets, JSON export/import, and style reset.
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
        ConfigureRanges();
        LoadFromConfig();
    }

    public void RefreshFromConfig() => LoadFromConfig();

    private void ConfigureRanges()
    {
        SetRange(InfillOpacitySlider, InfillOpacityBox, 0, 1);
        SetRange(HeaderOpacitySlider, HeaderOpacityBox, 0, 1);
        SetRange(TabStripOpacitySlider, TabStripOpacityBox, 0, 1);
        SetRange(ImageOpacitySlider, ImageOpacityBox, 0, 1);
        SetRange(BorderThicknessSlider, BorderThicknessBox, 0, 6);
        SetRange(CornerRadiusSlider, CornerRadiusBox, 0, 28);
        SetRange(ShadowOpacitySlider, ShadowOpacityBox, 0, 1);
        SetRange(ShadowBlurSlider, ShadowBlurBox, 0, 48);
        SetRange(ShadowOffsetYSlider, ShadowOffsetYBox, -20, 24);
        SetRange(IconSizeSlider, IconSizeBox, 24, 96);
        SetRange(FontSizeSlider, FontSizeBox, 9, 18);
        SetRange(TextOutlineThicknessSlider, TextOutlineThicknessBox, 0.5, 4);
    }

    private static void SetRange(Slider slider, NumberBox box, double min, double max)
    {
        slider.Maximum = max;
        slider.Minimum = min;
        box.Maximum = max;
        box.Minimum = min;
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
        KeepHistoryToggle.IsOn = _config.KeepForwardHistoryAtRoot;
        ShowPreviewToggle.IsOn = _config.ShowFilePreview;

        PresetCombo.ItemsSource = _presetService.Presets;
        if (_presetService.Presets.Count > 0) PresetCombo.SelectedIndex = 0;

        BackdropCombo.SelectedIndex = s.BackdropMode switch
        {
            BackdropMode.Mica => 1,
            BackdropMode.Solid => 2,
            BackdropMode.Transparent => 3,
            _ => 0
        };

        InfillColorBox.Text = s.InfillColor;
        SetPair(InfillOpacitySlider, InfillOpacityBox, s.InfillOpacity);
        HeaderColorBox.Text = s.HeaderColor;
        SetPair(HeaderOpacitySlider, HeaderOpacityBox, s.HeaderOpacity);
        TitleColorBox.Text = s.TitleColor;
        TitleAlignmentCombo.SelectedIndex = s.TitleAlignment switch
        {
            TitleAlignment.Center => 1,
            TitleAlignment.Right => 2,
            _ => 0
        };
        IconArrangementCombo.SelectedIndex = s.IconArrangement switch
        {
            IconArrangementMode.SnapToGrid => 1,
            IconArrangementMode.Freeform => 2,
            _ => 0
        };
        TabStripColorBox.Text = s.TabStripColor;
        SetPair(TabStripOpacitySlider, TabStripOpacityBox, s.TabStripOpacity);
        ActiveTabColorBox.Text = s.ActiveTabColor;
        TabTextColorBox.Text = s.TabTextColor;

        ImageStretchCombo.SelectedIndex = s.ImageStretch switch
        {
            BackgroundImageStretch.Uniform => 1,
            BackgroundImageStretch.Fill => 2,
            BackgroundImageStretch.None => 3,
            _ => 0
        };
        SetPair(ImageOpacitySlider, ImageOpacityBox, s.ImageOpacity);

        BorderColorBox.Text = s.BorderColor;
        SetPair(BorderThicknessSlider, BorderThicknessBox, s.BorderThickness);
        SetPair(CornerRadiusSlider, CornerRadiusBox, s.CornerRadius);

        ShadowToggle.IsOn = s.ShadowEnabled;
        ShadowColorBox.Text = s.ShadowColor;
        SetPair(ShadowOpacitySlider, ShadowOpacityBox, s.ShadowOpacity);
        SetPair(ShadowBlurSlider, ShadowBlurBox, s.ShadowBlurRadius);
        SetPair(ShadowOffsetYSlider, ShadowOffsetYBox, s.ShadowOffsetY);

        SetPair(IconSizeSlider, IconSizeBox, Math.Clamp(s.IconSize, 24, 96));
        SetPair(FontSizeSlider, FontSizeBox, Math.Clamp(s.FontSize, 9, 18));
        LabelColorBox.Text = s.LabelColor;
        TextOutlineToggle.IsOn = s.TextOutlineEnabled;
        TextOutlineColorBox.Text = s.TextOutlineColor;
        SetPair(TextOutlineThicknessSlider, TextOutlineThicknessBox, s.TextOutlineThickness);
        ShowExtToggle.IsOn = s.ShowFileExtensions;
        ShowHiddenToggle.IsOn = s.ShowHiddenFiles;

        UpdateColorSwatches();
        _isLoading = false;
    }

    private static void SetPair(Slider slider, NumberBox box, double value)
    {
        var clamped = Math.Clamp(value, slider.Minimum, slider.Maximum);
        slider.Value = clamped;
        box.Value = Math.Round(clamped, 2);
    }

    private void UpdateColorSwatches()
    {
        var s = _config.Style;
        InfillColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.InfillColor));
        HeaderColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.HeaderColor));
        TitleColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.TitleColor));
        TabStripColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.TabStripColor));
        ActiveTabColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.ActiveTabColor));
        TabTextColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.TabTextColor));
        BorderColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.BorderColor));
        ShadowColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.ShadowColor));
        LabelColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.LabelColor));
        TextOutlineColorBtn.Background = new SolidColorBrush(ParseColorSafe(s.TextOutlineColor));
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
        _config.KeepForwardHistoryAtRoot = KeepHistoryToggle.IsOn;
        _config.ShowFilePreview = ShowPreviewToggle.IsOn;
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
        if (TitleAlignmentCombo.SelectedItem is ComboBoxItem taItem && taItem.Tag is string taTag)
        {
            s.TitleAlignment = Enum.Parse<TitleAlignment>(taTag);
        }
        _onAppearanceChanged();
    }

    private void ArrangementCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        if (IconArrangementCombo.SelectedItem is ComboBoxItem aItem && aItem.Tag is string aTag)
        {
            _config.Style.IconArrangement = Enum.Parse<IconArrangementMode>(aTag);
            _onItemsChanged();
        }
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoading) return;
        var s = _config.Style;
        s.InfillColor = InfillColorBox.Text;
        s.HeaderColor = HeaderColorBox.Text;
        s.TitleColor = TitleColorBox.Text;
        s.TabStripColor = TabStripColorBox.Text;
        s.ActiveTabColor = ActiveTabColorBox.Text;
        s.TabTextColor = TabTextColorBox.Text;
        s.BorderColor = BorderColorBox.Text;
        s.ShadowColor = ShadowColorBox.Text;
        s.LabelColor = LabelColorBox.Text;
        s.TextOutlineColor = TextOutlineColorBox.Text;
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
            "Title" => _config.Style.TitleColor,
            "TabStrip" => _config.Style.TabStripColor,
            "ActiveTab" => _config.Style.ActiveTabColor,
            "TabText" => _config.Style.TabTextColor,
            "Border" => _config.Style.BorderColor,
            "Shadow" => _config.Style.ShadowColor,
            "Label" => _config.Style.LabelColor,
            "TextOutline" => _config.Style.TextOutlineColor,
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
                case "Title": TitleColorBox.Text = hex; break;
                case "TabStrip": TabStripColorBox.Text = hex; break;
                case "ActiveTab": ActiveTabColorBox.Text = hex; break;
                case "TabText": TabTextColorBox.Text = hex; break;
                case "Border": BorderColorBox.Text = hex; break;
                case "Shadow": ShadowColorBox.Text = hex; break;
                case "Label": LabelColorBox.Text = hex; break;
                case "TextOutline": TextOutlineColorBox.Text = hex; break;
            }
        };

        var flyout = new Flyout
        {
            Content = picker,
            ShouldConstrainToRootBounds = false,
            Placement = FlyoutPlacementMode.RightEdgeAlignedTop
        };
        flyout.ShowAt(btn);
    }

    private void StyleSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isLoading) return;
        _isLoading = true;
        InfillOpacityBox.Value = Math.Round(InfillOpacitySlider.Value, 2);
        HeaderOpacityBox.Value = Math.Round(HeaderOpacitySlider.Value, 2);
        TabStripOpacityBox.Value = Math.Round(TabStripOpacitySlider.Value, 2);
        ImageOpacityBox.Value = Math.Round(ImageOpacitySlider.Value, 2);
        BorderThicknessBox.Value = Math.Round(BorderThicknessSlider.Value, 2);
        CornerRadiusBox.Value = Math.Round(CornerRadiusSlider.Value, 2);
        ShadowOpacityBox.Value = Math.Round(ShadowOpacitySlider.Value, 2);
        ShadowBlurBox.Value = Math.Round(ShadowBlurSlider.Value, 2);
        ShadowOffsetYBox.Value = Math.Round(ShadowOffsetYSlider.Value, 2);
        IconSizeBox.Value = Math.Round(IconSizeSlider.Value, 2);
        FontSizeBox.Value = Math.Round(FontSizeSlider.Value, 2);
        TextOutlineThicknessBox.Value = Math.Round(TextOutlineThicknessSlider.Value, 2);
        _isLoading = false;
        CommitNumericStyle();
    }

    private void StyleNumberBox_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_isLoading) return;
        _isLoading = true;
        if (double.IsNaN(args.NewValue))
        {
            sender.Value = sender.Minimum;
        }
        InfillOpacitySlider.Value = Math.Clamp(InfillOpacityBox.Value, 0, 1);
        HeaderOpacitySlider.Value = Math.Clamp(HeaderOpacityBox.Value, 0, 1);
        TabStripOpacitySlider.Value = Math.Clamp(TabStripOpacityBox.Value, 0, 1);
        ImageOpacitySlider.Value = Math.Clamp(ImageOpacityBox.Value, 0, 1);
        BorderThicknessSlider.Value = Math.Clamp(BorderThicknessBox.Value, 0, 6);
        CornerRadiusSlider.Value = Math.Clamp(CornerRadiusBox.Value, 0, 28);
        ShadowOpacitySlider.Value = Math.Clamp(ShadowOpacityBox.Value, 0, 1);
        ShadowBlurSlider.Value = Math.Clamp(ShadowBlurBox.Value, 0, 48);
        ShadowOffsetYSlider.Value = Math.Clamp(ShadowOffsetYBox.Value, -20, 24);
        IconSizeSlider.Value = Math.Clamp(IconSizeBox.Value, 24, 96);
        FontSizeSlider.Value = Math.Clamp(FontSizeBox.Value, 9, 18);
        TextOutlineThicknessSlider.Value = Math.Clamp(TextOutlineThicknessBox.Value, 0.5, 4);
        _isLoading = false;
        CommitNumericStyle();
    }

    private void CommitNumericStyle()
    {
        var s = _config.Style;
        s.InfillOpacity = InfillOpacitySlider.Value;
        s.HeaderOpacity = HeaderOpacitySlider.Value;
        s.TabStripOpacity = TabStripOpacitySlider.Value;
        s.ImageOpacity = ImageOpacitySlider.Value;
        s.BorderThickness = BorderThicknessSlider.Value;
        s.CornerRadius = CornerRadiusSlider.Value;
        s.ShadowOpacity = ShadowOpacitySlider.Value;
        s.ShadowBlurRadius = ShadowBlurSlider.Value;
        s.ShadowOffsetY = ShadowOffsetYSlider.Value;
        s.IconSize = Math.Max(16.0, IconSizeSlider.Value);
        s.FontSize = Math.Max(6.0, FontSizeSlider.Value);
        s.TextOutlineThickness = Math.Clamp(TextOutlineThicknessSlider.Value, 0.5, 4);
        _onAppearanceChanged();
    }

    private void TextOutlineToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _config.Style.TextOutlineEnabled = TextOutlineToggle.IsOn;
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

    private async void ExportStyle_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, _ownerHwnd);
        picker.SuggestedFileName = $"{_config.Title}_style";
        picker.FileTypeChoices.Add("JSON File", [".json"]);

        var file = await picker.PickSaveFileAsync();
        if (file is not null)
        {
            ConfigService.ExportPanelStyle(_config.Style, file.Path);
        }
    }

    private async void ImportStyle_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, _ownerHwnd);
        picker.FileTypeFilter.Add(".json");

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var imported = ConfigService.ImportPanelStyle(file.Path);
        if (imported is null) return;

        _config.Style = imported;
        LoadFromConfig();
        _onAppearanceChanged();
        _onItemsChanged();
    }

    private void ResetStyle_Click(object sender, RoutedEventArgs e)
    {
        _config.Style = new PanelStyleConfig();
        LoadFromConfig();
        _onAppearanceChanged();
        _onItemsChanged();
    }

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

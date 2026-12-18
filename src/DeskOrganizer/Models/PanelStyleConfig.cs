namespace DeskOrganizer.Models;

public enum BackdropMode
{
    Acrylic,
    Mica,
    Solid,
    Transparent
}

public enum TitleAlignment
{
    Left,
    Center,
    Right
}

public enum IconArrangementMode
{
    TopLeft,
    SnapToGrid,
    Freeform
}

public enum BackgroundImageStretch
{
    UniformToFill,
    Uniform,
    Fill,
    None
}

/// <summary>
/// Per-panel visual customization settings (colors, border, infill, opacity, shadow, background image, typography).
/// </summary>
public sealed class PanelStyleConfig
{
    public BackdropMode BackdropMode { get; set; } = BackdropMode.Acrylic;

    // Infill & Opacity
    public string InfillColor { get; set; } = "#1E1E24";
    public double InfillOpacity { get; set; } = 0.78;
    public string HeaderColor { get; set; } = "#141418";
    public double HeaderOpacity { get; set; } = 0.85;
    public string TitleColor { get; set; } = "#F5F5F7";
    public TitleAlignment TitleAlignment { get; set; } = TitleAlignment.Left;
    public IconArrangementMode IconArrangement { get; set; } = IconArrangementMode.TopLeft;

    // Tab Strip
    public string TabStripColor { get; set; } = "#000000";
    public double TabStripOpacity { get; set; } = 0.25;
    public string ActiveTabColor { get; set; } = "#FFFFFF";
    public string TabTextColor { get; set; } = "#DCDCE6";

    // Custom Background Image
    public string? BackgroundImagePath { get; set; }
    public BackgroundImageStretch ImageStretch { get; set; } = BackgroundImageStretch.UniformToFill;
    public double ImageOpacity { get; set; } = 0.45;

    // Border & Shape
    public string BorderColor { get; set; } = "#40FFFFFF";
    public double BorderThickness { get; set; } = 1.0;
    public double CornerRadius { get; set; } = 12.0;

    // Custom DropShadow
    public bool ShadowEnabled { get; set; } = true;
    public string ShadowColor { get; set; } = "#000000";
    public double ShadowOpacity { get; set; } = 0.55;
    public double ShadowBlurRadius { get; set; } = 24.0;
    public double ShadowOffsetX { get; set; } = 0.0;
    public double ShadowOffsetY { get; set; } = 6.0;

    // Layout & Typography
    public double IconSize { get; set; } = 48.0;
    public double IconOpacity { get; set; } = 1.0;
    public double GridSpacing { get; set; } = 8.0;
    public string LabelColor { get; set; } = "#F5F5F7";
    public string FontFamily { get; set; } = "Segoe UI Variable";
    public double FontSize { get; set; } = 12.0;
    public bool TextOutlineEnabled { get; set; } = false;
    public string TextOutlineColor { get; set; } = "#000000";
    public double TextOutlineThickness { get; set; } = 1.0;
    public bool ShowFileExtensions { get; set; } = false;
    public bool ShowHiddenFiles { get; set; } = false;

    public PanelStyleConfig Clone() => (PanelStyleConfig)MemberwiseClone();
}

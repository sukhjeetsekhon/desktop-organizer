using CommunityToolkit.Mvvm.ComponentModel;
using DeskOrganizer.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace DeskOrganizer.ViewModels;

/// <summary>
/// UI-bound representation of a <see cref="FrameItem"/> with async-loaded shell icon/thumbnail.
/// </summary>
public sealed class FrameItemViewModel : ObservableObject
{
    private ImageSource? _icon;
    private double _iconSize = 48.0;
    private Brush? _labelBrush;
    private Brush? _outlineBrush;
    private Visibility _outlineVisibility = Visibility.Collapsed;
    private double _fontSize = 11.5;

    public FrameItemViewModel(FrameItem model, string? relativePathSubtitle = null)
    {
        Model = model;
        RelativePathSubtitle = relativePathSubtitle;
    }

    public FrameItem Model { get; }
    public string Path => Model.Path;
    public string DisplayName => Model.DisplayName;
    public bool IsFolder => Model.IsFolder;
    public string? RelativePathSubtitle { get; }

    public ImageSource? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }

    public double IconSize
    {
        get => _iconSize;
        set => SetProperty(ref _iconSize, value);
    }

    public Brush? LabelBrush
    {
        get => _labelBrush;
        set => SetProperty(ref _labelBrush, value);
    }

    public Brush? OutlineBrush
    {
        get => _outlineBrush;
        set => SetProperty(ref _outlineBrush, value);
    }

    public Visibility OutlineVisibility
    {
        get => _outlineVisibility;
        set => SetProperty(ref _outlineVisibility, value);
    }

    public double FontSize
    {
        get => _fontSize;
        set => SetProperty(ref _fontSize, value);
    }
}

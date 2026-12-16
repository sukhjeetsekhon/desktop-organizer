using System.Diagnostics;
using System.Runtime.InteropServices;
using DeskOrganizer.Interop;
using DeskOrganizer.Models;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace DeskOrganizer.Views;

/// <summary>
/// Frameless, desktop-pinned organizer panel window supporting tabs, custom styling, and roll-up.
/// </summary>
public sealed partial class FrameWindow : Window
{
    private readonly PanelConfig _config;
    private readonly Action _onConfigChanged;
    private readonly Win32WindowHelper _win32Helper;
    private readonly IntPtr _hwnd;

    private bool _isDragging;
    private POINT _dragStartScreen;
    private PointInt32 _dragStartWindowPos;
    private double _expandedHeight;

    public FrameWindow(PanelConfig config, Action onConfigChanged)
    {
        _config = config;
        _onConfigChanged = onConfigChanged;
        _expandedHeight = config.Height;

        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        _win32Helper = new Win32WindowHelper(_hwnd)
        {
            PinToBottom = !config.BringToFront
        };

        ConfigurePresenter();
        ApplyStyle();
        BuildTabs();
        LoadActiveTabItems();

        Closed += (_, _) => _win32Helper.Dispose();
    }

    public PanelConfig Config => _config;

    public void SetPeek(bool peek) => _win32Helper.SetPeekTopmost(peek);

    private void ConfigurePresenter()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = !_config.IsLocked;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        var targetHeight = _config.IsRolledUp ? 36 : (int)_config.Height;
        AppWindow.MoveAndResize(new RectInt32(
            (int)_config.X,
            (int)_config.Y,
            (int)_config.Width,
            targetHeight));

        AppWindow.Changed += AppWindow_Changed;
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange)
        {
            _config.X = sender.Position.X;
            _config.Y = sender.Position.Y;
            _onConfigChanged();
        }

        if (args.DidSizeChange && !_config.IsRolledUp)
        {
            _config.Width = sender.Size.Width;
            _config.Height = sender.Size.Height;
            _expandedHeight = _config.Height;
            _onConfigChanged();
        }
    }

    public void ApplyStyle()
    {
        var style = _config.Style;
        TitleText.Text = _config.Title;

        // Backdrop
        SystemBackdrop = style.BackdropMode switch
        {
            BackdropMode.Acrylic => new DesktopAcrylicBackdrop(),
            BackdropMode.Mica => new MicaBackdrop(),
            _ => null
        };

        // Infill & Border
        PanelBorder.Background = new SolidColorBrush(ParseColor(style.InfillColor, style.InfillOpacity));
        HeaderBar.Background = new SolidColorBrush(ParseColor(style.HeaderColor, style.HeaderOpacity));
        PanelBorder.BorderBrush = new SolidColorBrush(ParseColor(style.BorderColor, 1.0));
        PanelBorder.BorderThickness = new Thickness(style.BorderThickness);
        PanelBorder.CornerRadius = new CornerRadius(style.CornerRadius);

        // Optional Custom Background Image
        if (!string.IsNullOrWhiteSpace(style.BackgroundImagePath) && File.Exists(style.BackgroundImagePath))
        {
            BackgroundImage.Source = new BitmapImage(new Uri(style.BackgroundImagePath));
            BackgroundImage.Opacity = style.ImageOpacity;
            BackgroundImage.Stretch = style.ImageStretch switch
            {
                BackgroundImageStretch.Uniform => Stretch.Uniform,
                BackgroundImageStretch.Fill => Stretch.Fill,
                BackgroundImageStretch.None => Stretch.None,
                _ => Stretch.UniformToFill
            };
            BackgroundImage.Visibility = Visibility.Visible;
        }
        else
        {
            BackgroundImage.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildTabs()
    {
        TabStripPanel.Children.Clear();
        for (var i = 0; i < _config.Tabs.Count; i++)
        {
            var tab = _config.Tabs[i];
            var index = i;
            var isActive = index == _config.ActiveTabIndex;

            var btn = new Button
            {
                Content = tab.Title,
                FontSize = 12,
                Padding = new Thickness(10, 3, 10, 3),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(isActive ? Colors.White : Color.FromArgb(190, 220, 220, 230)),
                Background = new SolidColorBrush(isActive
                    ? Color.FromArgb(90, 255, 255, 255)
                    : Colors.Transparent)
            };

            btn.Click += (_, _) =>
            {
                _config.ActiveTabIndex = index;
                BuildTabs();
                LoadActiveTabItems();
                _onConfigChanged();
            };

            TabStripPanel.Children.Add(btn);
        }
    }

    private void LoadActiveTabItems()
    {
        if (_config.Tabs.Count == 0)
        {
            ItemsGrid.ItemsSource = Array.Empty<FrameItem>();
            return;
        }

        var idx = Math.Clamp(_config.ActiveTabIndex, 0, _config.Tabs.Count - 1);
        var tab = _config.Tabs[idx];

        if (tab.TabType == TabType.VirtualGroup)
        {
            ItemsGrid.ItemsSource = tab.Items.OrderBy(x => x.SortOrder).ToList();
            return;
        }

        if (string.IsNullOrWhiteSpace(tab.FolderPath) || !Directory.Exists(tab.FolderPath))
        {
            ItemsGrid.ItemsSource = Array.Empty<FrameItem>();
            return;
        }

        var showHidden = _config.Style.ShowHiddenFiles;
        var showExt = _config.Style.ShowFileExtensions;
        var items = new List<FrameItem>();

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(tab.FolderPath))
            {
                var attrs = File.GetAttributes(entry);
                if (!showHidden && (attrs & FileAttributes.Hidden) != 0)
                {
                    continue;
                }

                var isDir = (attrs & FileAttributes.Directory) != 0;
                var name = isDir || showExt
                    ? Path.GetFileName(entry)
                    : Path.GetFileNameWithoutExtension(entry);

                items.Add(new FrameItem
                {
                    Path = entry,
                    DisplayName = string.IsNullOrEmpty(name) ? Path.GetFileName(entry) : name,
                    IsFolder = isDir
                });
            }
        }
        catch
        {
            // Ignore inaccessible directories
        }

        ItemsGrid.ItemsSource = items
            .OrderByDescending(x => x.IsFolder)
            .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void HeaderBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_config.IsLocked) return;
        if (!e.GetCurrentPoint(HeaderBar).Properties.IsLeftButtonPressed) return;

        _isDragging = true;
        GetCursorPos(out _dragStartScreen);
        _dragStartWindowPos = AppWindow.Position;
        HeaderBar.CapturePointer(e.Pointer);
    }

    private void HeaderBar_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        GetCursorPos(out var current);
        var dx = current.X - _dragStartScreen.X;
        var dy = current.Y - _dragStartScreen.Y;
        AppWindow.Move(new PointInt32(_dragStartWindowPos.X + dx, _dragStartWindowPos.Y + dy));
    }

    private void HeaderBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        HeaderBar.ReleasePointerCapture(e.Pointer);
    }

    private void RollUpButton_Click(object sender, RoutedEventArgs e)
    {
        _config.IsRolledUp = !_config.IsRolledUp;
        var newHeight = _config.IsRolledUp ? 36 : (int)Math.Max(_expandedHeight, 120);
        TabStripPanel.Visibility = _config.IsRolledUp ? Visibility.Collapsed : Visibility.Visible;
        ContentHost.Visibility = _config.IsRolledUp ? Visibility.Collapsed : Visibility.Visible;
        AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, newHeight));
        _onConfigChanged();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        // Phase 4 will open PanelSettingsFlyout here; for now, toggle lock state feedback.
        var flyout = new MenuFlyout();
        var lockItem = new ToggleMenuFlyoutItem
        {
            Text = "Lock Position & Size",
            IsChecked = _config.IsLocked
        };
        lockItem.Click += (_, _) =>
        {
            _config.IsLocked = lockItem.IsChecked;
            if (AppWindow.Presenter is OverlappedPresenter p)
            {
                p.IsResizable = !_config.IsLocked;
            }
            _onConfigChanged();
        };
        flyout.Items.Add(lockItem);
        flyout.ShowAt(SettingsButton);
    }

    private void ItemsGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not FrameItem item || string.IsNullOrWhiteSpace(item.Path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures
        }
    }

    private static Color ParseColor(string hex, double opacity)
    {
        hex = hex.TrimStart('#');
        byte a = (byte)(Math.Clamp(opacity, 0.0, 1.0) * 255);
        byte r = 30, g = 30, b = 36;

        if (hex.Length == 6)
        {
            r = Convert.ToByte(hex[..2], 16);
            g = Convert.ToByte(hex[2..4], 16);
            b = Convert.ToByte(hex[4..6], 16);
        }
        else if (hex.Length == 8)
        {
            var hexA = Convert.ToByte(hex[..2], 16);
            a = (byte)(hexA * Math.Clamp(opacity, 0.0, 1.0));
            r = Convert.ToByte(hex[2..4], 16);
            g = Convert.ToByte(hex[4..6], 16);
            b = Convert.ToByte(hex[6..8], 16);
        }

        return Color.FromArgb(a, r, g, b);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
}

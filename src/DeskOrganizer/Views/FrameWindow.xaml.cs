using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using DeskOrganizer.Interop;
using DeskOrganizer.Models;
using DeskOrganizer.Services;
using DeskOrganizer.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using WinRT.Interop;
using WinUIInput = Microsoft.UI.Input.InputKeyboardSource;

namespace DeskOrganizer.Views;

/// <summary>
/// Frameless, desktop-pinned organizer panel window supporting tabs, live folder watching,
/// real Windows Shell icons/context menus, subfolder search, Explorer drag-and-drop, and Fences behaviors.
/// </summary>
public sealed partial class FrameWindow : Window
{
    private readonly PanelConfig _config;
    private readonly ShellService _shellService;
    private readonly SearchService _searchService;
    private readonly DragDropService _dragDropService;
    private readonly VirtualDesktopService _virtualDesktopService;
    private readonly PresetService _presetService;
    private readonly Func<FrameWindow, int, int, PointInt32> _snapPosition;
    private readonly Action<PanelStyleConfig> _onApplyStyleToAll;
    private readonly Action<FrameWindow> _onDeletePanel;
    private readonly Action _onConfigChanged;
    private readonly Win32WindowHelper _win32Helper;
    private readonly FolderWatcherService _watcherService;
    private readonly IntPtr _hwnd;

    private SpriteVisual? _shadowVisual;
    private DropShadow? _dropShadow;

    private sealed class TabNavigationState
    {
        public string? CurrentPath { get; set; }
        public Stack<string?> BackStack { get; } = new();
        public Stack<string?> ForwardStack { get; } = new();
    }

    private readonly ObservableCollection<FrameItemViewModel> _items = [];
    private readonly Dictionary<string, TabNavigationState> _tabNavStates = new();
    private CancellationTokenSource? _iconLoadCts;
    private CancellationTokenSource? _searchCts;
    private string? _loadedBgImagePath;

    private bool _isDragging;
    private POINT _dragStartScreen;
    private PointInt32 _dragStartWindowPos;
    private double _expandedHeight;
    private bool _hoverExpanded;
    private bool _isSettingsFlyoutOpen;
    private bool _isInternalDrag;
    private BackdropMode? _currentBackdropMode;
    private Flyout? _settingsFlyout;
    private PanelSettingsFlyout? _panelSettingsControl;
    private CancellationTokenSource? _previewCts;
    private List<string> _activeDragPaths = [];

    private readonly Model3DPreviewService _model3DService = new();
    private Model3DPreviewService.MeshData? _activeMesh3D;
    private float _meshYaw = 0.6f;
    private float _meshPitch = 0.4f;
    private float _meshZoom = 1.0f;
    private bool _isOrbiting3D;
    private Windows.Foundation.Point _orbitStartPt;

    private bool _isResizingEdge;
    private string _resizeEdgeTag = string.Empty;
    private POINT _resizeStartCursor;
    private RectInt32 _resizeStartBounds;

    public FrameWindow(
        PanelConfig config,
        ShellService shellService,
        SearchService searchService,
        DragDropService dragDropService,
        VirtualDesktopService virtualDesktopService,
        PresetService presetService,
        Func<FrameWindow, int, int, PointInt32> snapPosition,
        Action<PanelStyleConfig> onApplyStyleToAll,
        Action<FrameWindow> onDeletePanel,
        Action onConfigChanged)
    {
        _config = config;
        _shellService = shellService;
        _searchService = searchService;
        _dragDropService = dragDropService;
        _virtualDesktopService = virtualDesktopService;
        _presetService = presetService;
        _snapPosition = snapPosition;
        _onApplyStyleToAll = onApplyStyleToAll;
        _onDeletePanel = onDeletePanel;
        _onConfigChanged = onConfigChanged;
        _expandedHeight = config.Height;

        InitializeComponent();

        ItemsGrid.ItemsSource = _items;

        _hwnd = WindowNative.GetWindowHandle(this);
        _win32Helper = new Win32WindowHelper(_hwnd)
        {
            PinToBottom = !config.BringToFront,
            AllowEdgeResize = !config.IsLocked
        };

        _watcherService = new FolderWatcherService(() =>
            DispatcherQueue.TryEnqueue(() =>
            {
                if (string.IsNullOrWhiteSpace(SearchBox.Text))
                {
                    LoadActiveTabItems();
                }
            }));

        InitializeDropShadow();
        ConfigurePresenter();
        ApplyStyle();
        BuildTabs();
        LoadActiveTabItems();

        if (!string.IsNullOrWhiteSpace(_config.VirtualDesktopId) &&
            Guid.TryParse(_config.VirtualDesktopId, out var vdId))
        {
            _virtualDesktopService.MoveWindowToDesktop(_hwnd, vdId);
        }

        Closed += (_, _) =>
        {
            _iconLoadCts?.Cancel();
            _searchCts?.Cancel();
            _previewCts?.Cancel();
            PreviewMedia.Source = null;
            _watcherService.Dispose();
            _win32Helper.Dispose();
        };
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

        var targetHeight = _config.IsRolledUp ? GetCollapsedPixelHeight() : (int)_config.Height;
        SetRolledUpVisualState(_config.IsRolledUp, animate: false);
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

        if (args.DidSizeChange && !_config.IsRolledUp && !_hoverExpanded)
        {
            _config.Width = sender.Size.Width;
            _config.Height = sender.Size.Height;
            _expandedHeight = _config.Height;
            _onConfigChanged();
        }
    }

    private void InitializeDropShadow()
    {
        var compositor = ElementCompositionPreview.GetElementVisual(ShadowHost).Compositor;
        _dropShadow = compositor.CreateDropShadow();
        _shadowVisual = compositor.CreateSpriteVisual();
        _shadowVisual.Shadow = _dropShadow;
        ElementCompositionPreview.SetElementChildVisual(ShadowHost, _shadowVisual);
    }

    private void PanelBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_shadowVisual is not null)
        {
            _shadowVisual.Size = new Vector2((float)e.NewSize.Width, (float)e.NewSize.Height);
        }
    }

    private double GetDpiScale()
    {
        var dpi = GetDpiForWindow(_hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private int GetCollapsedPixelHeight()
    {
        var shadowMargin = _config.Style.ShadowEnabled ? 20.0 : 0.0;
        var logicalHeight = 42.0 + (_config.Style.BorderThickness * 2.0) + shadowMargin + 4.0;
        return (int)Math.Ceiling(logicalHeight * GetDpiScale());
    }

    public void ApplyStyle()
    {
        var style = _config.Style;
        TitleText.Text = _config.Title;

        RootContainer.Padding = new Thickness(style.ShadowEnabled ? 10 : 0);

        if (_dropShadow is not null && _shadowVisual is not null)
        {
            _dropShadow.Color = ParseColor(style.ShadowColor, 1.0);
            _dropShadow.Opacity = style.ShadowEnabled ? (float)Math.Clamp(style.ShadowOpacity, 0, 1) : 0f;
            _dropShadow.BlurRadius = (float)Math.Clamp(style.ShadowBlurRadius, 0, 72);
            _dropShadow.Offset = new Vector3((float)style.ShadowOffsetX, (float)style.ShadowOffsetY, 0f);
            _shadowVisual.Size = new Vector2((float)PanelBorder.ActualWidth, (float)PanelBorder.ActualHeight);
        }

        if (_currentBackdropMode != style.BackdropMode)
        {
            _currentBackdropMode = style.BackdropMode;
            _win32Helper.SetTransparentBehind(false);
            _win32Helper.SetColorKeyTransparency(false);
            SystemBackdrop = style.BackdropMode switch
            {
                BackdropMode.Acrylic => new DesktopAcrylicBackdrop(),
                BackdropMode.Mica => new MicaBackdrop(),
                _ => null
            };
        }

        if (style.BackdropMode == BackdropMode.Transparent)
        {
            _win32Helper.SetWindowOpacity(Math.Clamp(style.InfillOpacity, 0.15, 1.0));
        }
        else
        {
            _win32Helper.SetWindowOpacity(1.0);
        }

        RootContainer.Background = new SolidColorBrush(Colors.Transparent);
        PanelBorder.Background = new SolidColorBrush(ParseColor(style.InfillColor, style.InfillOpacity));
        HeaderBar.Background = new SolidColorBrush(ParseColor(style.HeaderColor, style.HeaderOpacity));
        TabStripRow.Background = new SolidColorBrush(ParseColor(style.TabStripColor, style.TabStripOpacity));

        TitleText.Foreground = new SolidColorBrush(ParseColor(style.TitleColor, 1.0));
        TitleText.HorizontalAlignment = style.TitleAlignment switch
        {
            TitleAlignment.Center => HorizontalAlignment.Center,
            TitleAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };
        TitleText.TextAlignment = style.TitleAlignment switch
        {
            TitleAlignment.Center => TextAlignment.Center,
            TitleAlignment.Right => TextAlignment.Right,
            _ => TextAlignment.Left
        };

        var outlineBrush = new SolidColorBrush(ParseColor(style.TextOutlineColor, 1.0));
        var outlineVis = style.TextOutlineEnabled ? Visibility.Visible : Visibility.Collapsed;
        var t = Math.Clamp(style.TextOutlineThickness, 0.5, 4.0);
        TitleOutlineL.Foreground = outlineBrush; TitleOutlineL.Visibility = outlineVis; TitleOutlineL.Margin = new Thickness(-t, 0, t, 0);
        TitleOutlineR.Foreground = outlineBrush; TitleOutlineR.Visibility = outlineVis; TitleOutlineR.Margin = new Thickness(t, 0, -t, 0);
        TitleOutlineT.Foreground = outlineBrush; TitleOutlineT.Visibility = outlineVis; TitleOutlineT.Margin = new Thickness(0, -t, 0, t);
        TitleOutlineB.Foreground = outlineBrush; TitleOutlineB.Visibility = outlineVis; TitleOutlineB.Margin = new Thickness(0, t, 0, -t);
        HeaderBar.Background = new SolidColorBrush(ParseColor(style.HeaderColor, style.HeaderOpacity));
        PanelBorder.BorderBrush = new SolidColorBrush(ParseColor(style.BorderColor, 1.0));
        PanelBorder.BorderThickness = new Thickness(style.BorderThickness);
        PanelBorder.CornerRadius = new CornerRadius(style.CornerRadius);
        BackgroundImageClip.CornerRadius = new CornerRadius(style.CornerRadius);
        UpdateTabButtonStyles();

        var labelBrush = new SolidColorBrush(ParseColor(style.LabelColor, 1.0));
        var safeFontSize = Math.Max(6.0, style.FontSize);
        var safeIconSize = Math.Max(16.0, style.IconSize);
        foreach (var vm in _items)
        {
            vm.IconSize = safeIconSize;
            vm.FontSize = safeFontSize;
            vm.LabelBrush = labelBrush;
            vm.OutlineBrush = outlineBrush;
            vm.OutlineVisibility = outlineVis;
        }

        if (style.IconArrangement != IconArrangementMode.TopLeft && _items.Count > 0)
        {
            RenderFreeformCanvas();
        }

        if (!string.IsNullOrWhiteSpace(style.BackgroundImagePath) && File.Exists(style.BackgroundImagePath))
        {
            BackgroundImage.Opacity = style.ImageOpacity;
            BackgroundImage.Stretch = style.ImageStretch switch
            {
                BackgroundImageStretch.Uniform => Stretch.Uniform,
                BackgroundImageStretch.Fill => Stretch.Fill,
                BackgroundImageStretch.None => Stretch.None,
                _ => Stretch.UniformToFill
            };
            BackgroundImageClip.Visibility = Visibility.Visible;

            if (!string.Equals(_loadedBgImagePath, style.BackgroundImagePath, StringComparison.OrdinalIgnoreCase))
            {
                _loadedBgImagePath = style.BackgroundImagePath;
                _ = LoadBackgroundImageAsync(style.BackgroundImagePath);
            }
        }
        else
        {
            _loadedBgImagePath = null;
            BackgroundImage.Source = null;
            BackgroundImageClip.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadBackgroundImageAsync(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var ras = fs.AsRandomAccessStream();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(ras);
            if (string.Equals(_loadedBgImagePath, path, StringComparison.OrdinalIgnoreCase))
            {
                BackgroundImage.Source = bitmap;
            }
        }
        catch
        {
            // Ignore unreadable/corrupt image files
        }
    }

    private TabNavigationState GetNavState(TabConfig tab)
    {
        if (!_tabNavStates.TryGetValue(tab.TabId, out var state))
        {
            state = new TabNavigationState();
            _tabNavStates[tab.TabId] = state;
        }
        return state;
    }

    private void NavigateTo(string? targetPath)
    {
        var tab = GetActiveTab();
        if (tab is null) return;

        var nav = GetNavState(tab);
        var current = nav.CurrentPath;
        if (string.Equals(current, targetPath, StringComparison.OrdinalIgnoreCase)) return;

        if (string.IsNullOrWhiteSpace(targetPath) && !_config.KeepForwardHistoryAtRoot)
        {
            nav.BackStack.Clear();
            nav.ForwardStack.Clear();
            nav.CurrentPath = null;
            LoadActiveTabItems();
            return;
        }

        nav.BackStack.Push(current);
        nav.ForwardStack.Clear();
        nav.CurrentPath = targetPath;
        LoadActiveTabItems();
    }

    private void GoBack()
    {
        var tab = GetActiveTab();
        if (tab is null) return;

        var nav = GetNavState(tab);
        if (nav.BackStack.Count == 0) return;

        var next = nav.BackStack.Pop();
        if (string.IsNullOrWhiteSpace(next) && !_config.KeepForwardHistoryAtRoot)
        {
            nav.BackStack.Clear();
            nav.ForwardStack.Clear();
        }
        else
        {
            nav.ForwardStack.Push(nav.CurrentPath);
        }
        nav.CurrentPath = next;
        LoadActiveTabItems();
    }

    private void GoForward()
    {
        var tab = GetActiveTab();
        if (tab is null) return;

        var nav = GetNavState(tab);
        if (nav.ForwardStack.Count == 0) return;

        nav.BackStack.Push(nav.CurrentPath);
        nav.CurrentPath = nav.ForwardStack.Pop();
        LoadActiveTabItems();
    }

    private void GoUp()
    {
        var tab = GetActiveTab();
        if (tab is null) return;

        var nav = GetNavState(tab);
        if (string.IsNullOrWhiteSpace(nav.CurrentPath)) return;

        if (tab.TabType == TabType.VirtualGroup)
        {
            var parent = Directory.GetParent(nav.CurrentPath)?.FullName;
            // If we're at the first folder navigated from the virtual group, go back to virtual root (null)
            NavigateTo(parent is not null && nav.BackStack.Any(p => p is not null) ? parent : null);
            return;
        }

        var parentDir = Directory.GetParent(nav.CurrentPath)?.FullName;
        if (string.IsNullOrWhiteSpace(parentDir) ||
            string.Equals(nav.CurrentPath, tab.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            NavigateTo(null);
        }
        else if (string.Equals(parentDir, tab.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            NavigateTo(null);
        }
        else
        {
            NavigateTo(parentDir);
        }
    }

    private TabConfig? GetActiveTab()
    {
        if (_config.Tabs.Count == 0) return null;
        var idx = Math.Clamp(_config.ActiveTabIndex, 0, _config.Tabs.Count - 1);
        return _config.Tabs[idx];
    }

    private void UpdateTabButtonStyles()
    {
        var activeTabColor = ParseColor(_config.Style.ActiveTabColor, 0.35);
        var tabTextColor = ParseColor(_config.Style.TabTextColor, 1.0);
        var inactiveTextColor = Color.FromArgb(190, tabTextColor.R, tabTextColor.G, tabTextColor.B);

        for (var i = 0; i < TabStripPanel.Children.Count; i++)
        {
            if (TabStripPanel.Children[i] is Button btn)
            {
                var isActive = i == _config.ActiveTabIndex;
                btn.Foreground = new SolidColorBrush(isActive ? tabTextColor : inactiveTextColor);
                btn.Background = new SolidColorBrush(isActive ? activeTabColor : Colors.Transparent);
            }
        }
    }

    private void BuildTabs()
    {
        var activeTabColor = ParseColor(_config.Style.ActiveTabColor, 0.35);
        var tabTextColor = ParseColor(_config.Style.TabTextColor, 1.0);
        var inactiveTextColor = Color.FromArgb(190, tabTextColor.R, tabTextColor.G, tabTextColor.B);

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
                AllowDrop = true,
                Foreground = new SolidColorBrush(isActive ? tabTextColor : inactiveTextColor),
                Background = new SolidColorBrush(isActive ? activeTabColor : Colors.Transparent)
            };

            btn.Click += (_, _) =>
            {
                if (index == _config.ActiveTabIndex)
                {
                    var nav = GetNavState(tab);
                    if (!string.IsNullOrWhiteSpace(nav.CurrentPath))
                    {
                        NavigateTo(null);
                    }
                    return;
                }
                _config.ActiveTabIndex = index;
                BuildTabs();
                RefreshCurrentView();
                _onConfigChanged();
            };

            btn.RightTapped += (_, e) =>
            {
                e.Handled = true;
                ShowTabContextMenu(btn, tab, index);
            };

            btn.DragOver += (_, e) =>
            {
                if (e.DataView.Contains(StandardDataFormats.StorageItems))
                {
                    e.AcceptedOperation = tab.TabType == TabType.VirtualGroup
                        ? DataPackageOperation.Copy
                        : DragDropService.GetRequestedFolderOperation(e.AllowedOperations);
                    e.Handled = true;
                }
            };

            btn.Drop += async (_, e) =>
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                e.Handled = true;
                var items = await e.DataView.GetStorageItemsAsync();
                if (await _dragDropService.DropIntoTabAsync(tab, null, items))
                {
                    _onConfigChanged();
                    if (index == _config.ActiveTabIndex) RefreshCurrentView();
                }
            };

            TabStripPanel.Children.Add(btn);
        }
    }

    private void ShowTabContextMenu(FrameworkElement anchor, TabConfig tab, int index)
    {
        var menu = new MenuFlyout();

        var renameItem = new MenuFlyoutItem { Text = "Rename Tab..." };
        renameItem.Click += async (_, _) =>
        {
            var input = new TextBox { Text = tab.Title };
            var dialog = new ContentDialog
            {
                Title = "Rename Tab",
                Content = input,
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                XamlRoot = RootContainer.XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
            {
                tab.Title = input.Text.Trim();
                BuildTabs();
                _onConfigChanged();
            }
        };
        menu.Items.Add(renameItem);

        var deleteItem = new MenuFlyoutItem
        {
            Text = "Delete Tab",
            IsEnabled = _config.Tabs.Count > 1
        };
        deleteItem.Click += (_, _) =>
        {
            if (_config.Tabs.Count <= 1) return;
            _tabNavStates.Remove(tab.TabId);
            _config.Tabs.RemoveAt(index);
            _config.ActiveTabIndex = Math.Clamp(_config.ActiveTabIndex, 0, _config.Tabs.Count - 1);
            BuildTabs();
            RefreshCurrentView();
            _onConfigChanged();
        };
        menu.Items.Add(deleteItem);

        menu.ShowAt(anchor);
    }

    private void RefreshCurrentView()
    {
        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
            _ = ExecuteSearchAsync(SearchBox.Text);
        else
            LoadActiveTabItems();
    }

    private void LoadActiveTabItems()
    {
        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        _iconLoadCts = new CancellationTokenSource();
        var ct = _iconLoadCts.Token;

        _items.Clear();

        var tab = GetActiveTab();
        if (tab is null)
        {
            _watcherService.Watch(null);
            BreadcrumbBar.Visibility = Visibility.Collapsed;
            return;
        }

        var nav = GetNavState(tab);

        if (tab.TabType == TabType.VirtualGroup && string.IsNullOrWhiteSpace(nav.CurrentPath))
        {
            _watcherService.Watch(null);
            UpdateNavigationBar(tab, nav);
            ItemsGrid.CanReorderItems = true;

            foreach (var item in tab.Items.OrderBy(x => x.SortOrder))
            {
                _items.Add(CreateItemVm(item));
            }
            _ = LoadIconsAsync(_items.ToList(), ct);
            return;
        }

        ItemsGrid.CanReorderItems = true;

        var activeFolder = !string.IsNullOrWhiteSpace(nav.CurrentPath) && Directory.Exists(nav.CurrentPath)
            ? nav.CurrentPath
            : tab.FolderPath;

        if (!string.IsNullOrWhiteSpace(nav.CurrentPath) && !Directory.Exists(nav.CurrentPath))
        {
            nav.CurrentPath = null;
            activeFolder = tab.FolderPath;
        }

        UpdateNavigationBar(tab, nav);

        if (string.IsNullOrWhiteSpace(activeFolder) || !Directory.Exists(activeFolder))
        {
            _watcherService.Watch(null);
            return;
        }

        _watcherService.Watch(activeFolder);

        var showHidden = _config.Style.ShowHiddenFiles;
        var showExt = _config.Style.ShowFileExtensions;
        var rawItems = new List<FrameItem>();

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(activeFolder))
            {
                var attrs = File.GetAttributes(entry);
                if (!showHidden && (attrs & System.IO.FileAttributes.Hidden) != 0)
                    continue;

                var isDir = (attrs & System.IO.FileAttributes.Directory) != 0;
                var name = isDir || showExt
                    ? Path.GetFileName(entry)
                    : Path.GetFileNameWithoutExtension(entry);

                rawItems.Add(new FrameItem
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

        var sorted = rawItems
            .OrderByDescending(x => x.IsFolder)
            .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tab.CustomFolderOrders.TryGetValue(activeFolder, out var customOrder) && customOrder.Count > 0)
        {
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < customOrder.Count; i++)
            {
                rank[customOrder[i]] = i;
            }

            sorted = sorted
                .OrderBy(x => rank.TryGetValue(x.Path, out var idx) ? idx : int.MaxValue)
                .ThenByDescending(x => x.IsFolder)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        foreach (var item in sorted)
        {
            _items.Add(CreateItemVm(item));
        }

        ApplyIconArrangementLayout();
        _ = LoadIconsAsync(_items.ToList(), ct);
    }

    private void ApplyIconArrangementLayout()
    {
        var isFree = _config.Style.IconArrangement != IconArrangementMode.TopLeft;
        ItemsGrid.Visibility = isFree ? Visibility.Collapsed : Visibility.Visible;
        FreeformScroll.Visibility = isFree ? Visibility.Visible : Visibility.Collapsed;
        if (isFree)
        {
            RenderFreeformCanvas();
        }
    }

    private void RenderFreeformCanvas()
    {
        FreeformCanvas.Children.Clear();
        var tab = GetActiveTab();
        if (tab is null) return;

        const double cellW = 96;
        const double cellH = 104;
        var cols = Math.Max(1, (int)((_config.Width - 36) / cellW));
        var labelBrush = new SolidColorBrush(ParseColor(_config.Style.LabelColor, 1.0));
        var safeFont = Math.Max(6.0, _config.Style.FontSize);
        var safeIcon = Math.Max(16.0, _config.Style.IconSize);

        for (var i = 0; i < _items.Count; i++)
        {
            var vm = _items[i];
            vm.LabelBrush = labelBrush;
            vm.FontSize = safeFont;
            vm.IconSize = safeIcon;

            double x, y;
            if (tab.FreeformPositions.TryGetValue(vm.Path, out var saved))
            {
                x = saved.X;
                y = saved.Y;
            }
            else
            {
                x = (i % cols) * cellW + 8;
                y = (i / cols) * cellH + 8;
            }

            var tile = new StackPanel
            {
                Width = Math.Max(86, safeIcon + 28),
                Padding = new Thickness(6),
                Spacing = 3,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Colors.Transparent),
                DataContext = vm
            };

            var img = new Image
            {
                Width = safeIcon,
                Height = safeIcon,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            img.SetBinding(Image.SourceProperty, new Microsoft.UI.Xaml.Data.Binding { Source = vm, Path = new PropertyPath(nameof(FrameItemViewModel.Icon)) });
            tile.Children.Add(img);
            tile.Children.Add(new TextBlock
            {
                Text = vm.DisplayName,
                Foreground = labelBrush,
                FontSize = safeFont,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            Canvas.SetLeft(tile, x);
            Canvas.SetTop(tile, y);

            var dragging = false;
            var startCursor = new POINT();
            double startX = x, startY = y;

            tile.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) return;
                dragging = true;
                GetCursorPos(out startCursor);
                startX = Canvas.GetLeft(tile);
                startY = Canvas.GetTop(tile);
                tile.CapturePointer(e.Pointer);
                if (_config.ShowFilePreview) _ = UpdatePreviewAsync(vm);
            };
            tile.PointerMoved += (_, _) =>
            {
                if (!dragging) return;
                GetCursorPos(out var cur);
                var scale = GetDpiScale();
                var nx = Math.Max(0, startX + (cur.X - startCursor.X) / scale);
                var ny = Math.Max(0, startY + (cur.Y - startCursor.Y) / scale);
                Canvas.SetLeft(tile, nx);
                Canvas.SetTop(tile, ny);
            };
            tile.PointerReleased += (_, e) =>
            {
                if (!dragging) return;
                dragging = false;
                tile.ReleasePointerCapture(e.Pointer);
                var fx = Canvas.GetLeft(tile);
                var fy = Canvas.GetTop(tile);
                if (_config.Style.IconArrangement == IconArrangementMode.SnapToGrid)
                {
                    fx = Math.Round(fx / cellW) * cellW + 8;
                    fy = Math.Round(fy / cellH) * cellH + 8;
                    Canvas.SetLeft(tile, fx);
                    Canvas.SetTop(tile, fy);
                }
                tab.FreeformPositions[vm.Path] = new ItemPosition { X = fx, Y = fy };
                _onConfigChanged();
            };
            tile.DoubleTapped += (_, _) =>
            {
                ItemsGrid.SelectedItem = vm;
                ItemsGrid_DoubleTapped(tile, new DoubleTappedRoutedEventArgs());
            };
            tile.RightTapped += (_, _) =>
            {
                GetCursorPos(out var pt);
                _shellService.ShowContextMenu(_hwnd, vm.Path, pt.X, pt.Y);
            };

            FreeformCanvas.Children.Add(tile);
        }
    }

    private void UpdateNavigationBar(TabConfig tab, TabNavigationState nav)
    {
        var hasPath = !string.IsNullOrWhiteSpace(nav.CurrentPath);
        var hasHistory = nav.BackStack.Count > 0 || nav.ForwardStack.Count > 0;
        if (!hasPath && !hasHistory)
        {
            BreadcrumbBar.Visibility = Visibility.Collapsed;
            return;
        }

        BreadcrumbBar.Visibility = Visibility.Visible;
        BackNavButton.IsEnabled = nav.BackStack.Count > 0;
        ForwardNavButton.IsEnabled = nav.ForwardStack.Count > 0;
        UpFolderButton.IsEnabled = hasPath;

        BreadcrumbSegmentsPanel.Children.Clear();
        AddBreadcrumbSegment(tab.Title, null, isCurrent: !hasPath);

        if (hasPath)
        {
            var current = nav.CurrentPath!;
            if (tab.TabType == TabType.FolderPortal &&
                !string.IsNullOrWhiteSpace(tab.FolderPath) &&
                current.StartsWith(tab.FolderPath, StringComparison.OrdinalIgnoreCase))
            {
                var rel = Path.GetRelativePath(tab.FolderPath, current);
                var parts = rel.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                var running = tab.FolderPath;
                for (var i = 0; i < parts.Length; i++)
                {
                    running = Path.Combine(running, parts[i]);
                    var target = running;
                    AddBreadcrumbSeparator();
                    AddBreadcrumbSegment(parts[i], target, isCurrent: i == parts.Length - 1);
                }
            }
            else
            {
                AddBreadcrumbSeparator();
                var name = Path.GetFileName(current);
                AddBreadcrumbSegment(string.IsNullOrEmpty(name) ? current : name, current, isCurrent: true);
            }
        }
    }

    private void AddBreadcrumbSeparator()
    {
        BreadcrumbSegmentsPanel.Children.Add(new TextBlock
        {
            Text = "›",
            Foreground = new SolidColorBrush(Color.FromArgb(140, 203, 213, 225)),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0)
        });
    }

    private void AddBreadcrumbSegment(string label, string? targetPath, bool isCurrent)
    {
        var btn = new Button
        {
            Content = label,
            FontSize = 11.5,
            Padding = new Thickness(5, 1, 5, 1),
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            AllowDrop = !isCurrent,
            IsEnabled = !isCurrent,
            Foreground = new SolidColorBrush(isCurrent ? Colors.White : Color.FromArgb(200, 203, 213, 225))
        };
        if (!isCurrent)
        {
            btn.Click += (_, _) => NavigateTo(targetPath);
            btn.DragOver += (_, e) =>
            {
                var tab = GetActiveTab();
                var dest = targetPath ?? tab?.FolderPath;
                if (string.IsNullOrWhiteSpace(dest)) return;
                if (e.DataView.Contains(StandardDataFormats.StorageItems) || _isInternalDrag)
                {
                    e.AcceptedOperation = DataPackageOperation.Move;
                    e.DragUIOverride.Caption = $"Move to {label}";
                    e.Handled = true;
                }
            };
            btn.Drop += async (_, e) =>
            {
                var tab = GetActiveTab();
                var dest = targetPath ?? tab?.FolderPath;
                if (tab is null || string.IsNullOrWhiteSpace(dest)) return;
                e.Handled = true;

                IReadOnlyList<IStorageItem>? droppedItems = null;
                if (e.DataView.Contains(StandardDataFormats.StorageItems))
                {
                    droppedItems = await e.DataView.GetStorageItemsAsync();
                }
                else if (_isInternalDrag)
                {
                    var selectedPaths = ItemsGrid.SelectedItems
                        .OfType<FrameItemViewModel>()
                        .Select(x => x.Path)
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .ToList();
                    if (selectedPaths.Count > 0)
                    {
                        droppedItems = await DragDropService.ResolveStorageItemsAsync(selectedPaths);
                    }
                }

                if (droppedItems is { Count: > 0 })
                {
                    var folderTab = new TabConfig { TabType = TabType.FolderPortal, FolderPath = dest };
                    if (await _dragDropService.DropIntoTabAsync(folderTab, dest, droppedItems))
                    {
                        _isInternalDrag = false;
                        _onConfigChanged();
                        RefreshCurrentView();
                    }
                }
            };
        }
        BreadcrumbSegmentsPanel.Children.Add(btn);
    }

    private FrameItemViewModel CreateItemVm(FrameItem model) => new(model)
    {
        IconSize = _config.Style.IconSize,
        FontSize = _config.Style.FontSize,
        LabelBrush = new SolidColorBrush(ParseColor(_config.Style.LabelColor, 1.0)),
        OutlineBrush = new SolidColorBrush(ParseColor(_config.Style.TextOutlineColor, 1.0)),
        OutlineVisibility = _config.Style.TextOutlineEnabled ? Visibility.Visible : Visibility.Collapsed
    };

    private async Task LoadIconsAsync(List<FrameItemViewModel> vms, CancellationToken ct)
    {
        var iconSize = Math.Clamp((int)(_config.Style.IconSize * GetDpiScale() * 2.0), 96, 256);
        foreach (var vm in vms)
        {
            if (ct.IsCancellationRequested) return;
            var icon = await _shellService.GetIconAsync(vm.Path, iconSize);
            if (ct.IsCancellationRequested) return;
            if (icon is not null)
            {
                vm.Icon = icon;
            }
        }
    }

    #region Search

    private void SearchToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (SearchBar.Visibility == Visibility.Visible)
        {
            CloseSearch();
        }
        else
        {
            SearchBar.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e) => CloseSearch();

    private void CloseSearch()
    {
        SearchBox.Text = string.Empty;
        SearchBar.Visibility = Visibility.Collapsed;
        LoadActiveTabItems();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _ = ExecuteSearchAsync(SearchBox.Text);
    }

    private void SearchOption_Changed(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            _ = ExecuteSearchAsync(SearchBox.Text);
        }
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            CloseSearch();
            e.Handled = true;
        }
    }

    private void RootContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(RootContainer).Properties;
        if (props.IsXButton1Pressed)
        {
            GoBack();
            e.Handled = true;
        }
        else if (props.IsXButton2Pressed)
        {
            GoForward();
            e.Handled = true;
        }
    }

    private void RootContainer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (SearchBar.Visibility == Visibility.Visible) return;

        var alt = WinUIInput.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (alt && e.Key == VirtualKey.Left)
        {
            GoBack();
            e.Handled = true;
            return;
        }
        if (alt && e.Key == VirtualKey.Right)
        {
            GoForward();
            e.Handled = true;
            return;
        }
        if (e.Key == VirtualKey.Back)
        {
            GoUp();
            e.Handled = true;
            return;
        }

        if (e.Key >= VirtualKey.A && e.Key <= VirtualKey.Z || e.Key >= VirtualKey.Number0 && e.Key <= VirtualKey.Number9)
        {
            SearchBar.Visibility = Visibility.Visible;
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private async Task ExecuteSearchAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        if (string.IsNullOrWhiteSpace(query))
        {
            LoadActiveTabItems();
            return;
        }

        try
        {
            await Task.Delay(120, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var allTabs = SearchAllTabsToggle.IsChecked == true;
        var useRegex = SearchRegexToggle.IsChecked == true;
        var results = await _searchService.SearchAsync(_config, _config.ActiveTabIndex, query, allTabs, useRegex, ct);
        if (ct.IsCancellationRequested) return;

        _iconLoadCts?.Cancel();
        _iconLoadCts?.Dispose();
        _iconLoadCts = new CancellationTokenSource();

        var labelBrush = new SolidColorBrush(ParseColor(_config.Style.LabelColor, 1.0));
        _items.Clear();
        foreach (var item in results)
        {
            item.LabelBrush = labelBrush;
            _items.Add(item);
        }

        _ = LoadIconsAsync(_items.ToList(), _iconLoadCts.Token);
    }

    #endregion

    #region Drag & Drop

    private void TabStrip_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = "Open as Folder Tab";
        }
    }

    private async void TabStrip_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var added = false;
        foreach (var item in items)
        {
            if (item is StorageFolder folder)
            {
                _config.Tabs.Add(new TabConfig
                {
                    Title = folder.Name,
                    TabType = TabType.FolderPortal,
                    FolderPath = folder.Path
                });
                _config.ActiveTabIndex = _config.Tabs.Count - 1;
                added = true;
            }
        }

        if (added)
        {
            BuildTabs();
            RefreshCurrentView();
            _onConfigChanged();
        }
    }

    private void ItemsGrid_DragOver(object sender, DragEventArgs e)
    {
        if (_isInternalDrag) return;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        var tab = GetActiveTab();
        if (tab is null) return;

        e.AcceptedOperation = tab.TabType == TabType.VirtualGroup
            ? DataPackageOperation.Copy
            : DragDropService.GetRequestedFolderOperation(e.AllowedOperations);
    }

    private async void ItemsGrid_Drop(object sender, DragEventArgs e)
    {
        if (_isInternalDrag) return;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var tab = GetActiveTab();
        if (tab is null) return;

        IReadOnlyList<IStorageItem> items;
        try
        {
            items = await e.DataView.GetStorageItemsAsync();
        }
        catch (COMException)
        {
            return;
        }
        var nav = GetNavState(tab);
        if (await _dragDropService.DropIntoTabAsync(tab, nav.CurrentPath, items))
        {
            _onConfigChanged();
            RefreshCurrentView();
        }
    }

    private void ItemTile_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not StackPanel panel || panel.DataContext is not FrameItemViewModel targetVm)
            return;

        if (!targetVm.IsFolder && !Directory.Exists(targetVm.Path))
            return;

        // Don't allow dropping a folder into itself
        if (_activeDragPaths.Any(p => string.Equals(p, targetVm.Path, StringComparison.OrdinalIgnoreCase)))
            return;

        if (e.DataView.Contains(StandardDataFormats.StorageItems) || (_isInternalDrag && _activeDragPaths.Count > 0))
        {
            panel.Background = new SolidColorBrush(Color.FromArgb(90, 56, 189, 248));
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = $"Move to {targetVm.DisplayName}";
            e.Handled = true;
        }
    }

    private void ItemTile_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is StackPanel panel)
        {
            panel.Background = new SolidColorBrush(Colors.Transparent);
        }
    }

    private async void ItemTile_Drop(object sender, DragEventArgs e)
    {
        if (sender is not StackPanel panel || panel.DataContext is not FrameItemViewModel targetVm)
            return;

        panel.Background = new SolidColorBrush(Colors.Transparent);
        if (!targetVm.IsFolder && !Directory.Exists(targetVm.Path))
            return;

        if (_activeDragPaths.Any(p => string.Equals(p, targetVm.Path, StringComparison.OrdinalIgnoreCase)))
            return;

        e.Handled = true;
        IReadOnlyList<IStorageItem>? droppedItems = null;
        try
        {
            if (_isInternalDrag && _activeDragPaths.Count > 0)
            {
                droppedItems = await DragDropService.ResolveStorageItemsAsync(_activeDragPaths);
            }
            else if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                droppedItems = await e.DataView.GetStorageItemsAsync();
            }
        }
        catch (COMException)
        {
            return;
        }

        if (droppedItems is { Count: > 0 })
        {
            var targetTab = new TabConfig { TabType = TabType.FolderPortal, FolderPath = targetVm.Path };
            if (await _dragDropService.DropIntoTabAsync(targetTab, targetVm.Path, droppedItems))
            {
                _isInternalDrag = false;
                _activeDragPaths.Clear();
                _onConfigChanged();
                RefreshCurrentView();
            }
        }
    }

    private void ItemsGrid_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        _isInternalDrag = true;
        var paths = e.Items
            .OfType<FrameItemViewModel>()
            .Select(x => x.Path)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();
        _activeDragPaths = paths;

        if (paths.Count == 0) return;

        // Only populate external StorageItems when dragging out of the panel;
        // internal GridView reordering is handled natively without showing "Move".
        e.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move | DataPackageOperation.Link;
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var storageItems = await DragDropService.ResolveStorageItemsAsync(paths);
                if (storageItems.Count > 0)
                {
                    request.SetData(storageItems);
                }
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    private void ItemsGrid_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (!_isInternalDrag) return;
        _isInternalDrag = false;
        _activeDragPaths.Clear();

        var tab = GetActiveTab();
        if (tab is null) return;

        var nav = GetNavState(tab);
        if (tab.TabType == TabType.VirtualGroup && string.IsNullOrWhiteSpace(nav.CurrentPath))
        {
            tab.Items.Clear();
            for (var i = 0; i < _items.Count; i++)
            {
                _items[i].Model.SortOrder = i;
                tab.Items.Add(_items[i].Model);
            }
            _onConfigChanged();
        }
        else
        {
            var folderKey = !string.IsNullOrWhiteSpace(nav.CurrentPath) ? nav.CurrentPath : tab.FolderPath;
            if (!string.IsNullOrWhiteSpace(folderKey))
            {
                tab.CustomFolderOrders[folderKey] = _items.Select(x => x.Path).ToList();
                _onConfigChanged();
            }
        }
    }

    #endregion

    #region Header, Roll-up, Ctrl+Scroll & Menus

    private void ContentHost_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var ctrl = WinUIInput.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;

        var delta = e.GetCurrentPoint(ContentHost).Properties.MouseWheelDelta;
        var nextSize = Math.Clamp(_config.Style.IconSize + (delta > 0 ? 4 : -4), 24, 96);
        if (Math.Abs(nextSize - _config.Style.IconSize) < 0.1) return;

        _config.Style.IconSize = nextSize;
        foreach (var vm in _items)
        {
            vm.IconSize = nextSize;
        }
        _onConfigChanged();
        e.Handled = true;
    }

    private void RootContainer_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_config.RollUpOnHover && _config.IsRolledUp && !_hoverExpanded)
        {
            _hoverExpanded = true;
            SetRolledUpVisualState(false);
            AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, (int)Math.Max(_expandedHeight, 120)));
        }
    }

    private void RootContainer_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_isSettingsFlyoutOpen) return;
        if (_hoverExpanded && _config.IsRolledUp)
        {
            _hoverExpanded = false;
            SetRolledUpVisualState(true);
            AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, GetCollapsedPixelHeight()));
        }
    }

    private void SetRolledUpVisualState(bool collapsed, bool animate = true)
    {
        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        TabStripRow.Visibility = vis;
        ContentHost.Visibility = vis;
        if (collapsed)
        {
            SearchBar.Visibility = Visibility.Collapsed;
            BreadcrumbBar.Visibility = Visibility.Collapsed;
        }

        var targetAngle = collapsed ? 180.0 : 0.0;
        if (!animate)
        {
            RollUpChevronRotate.Angle = targetAngle;
            return;
        }

        var anim = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = targetAngle,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase
            {
                EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut
            }
        };
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, RollUpChevronRotate);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, "Angle");
        sb.Children.Add(anim);
        sb.Begin();
    }

    private void BackNavButton_Click(object sender, RoutedEventArgs e) => GoBack();

    private void ForwardNavButton_Click(object sender, RoutedEventArgs e) => GoForward();

    private void UpFolderButton_Click(object sender, RoutedEventArgs e) => NavigateTo(null);

    private void AddTabButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();

        var addFolderItem = new MenuFlyoutItem { Text = "New Folder Portal Tab..." };
        addFolderItem.Click += async (_, _) =>
        {
            var picker = new FolderPicker();
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder is null) return;

            _config.Tabs.Add(new TabConfig
            {
                Title = folder.Name,
                TabType = TabType.FolderPortal,
                FolderPath = folder.Path
            });
            _config.ActiveTabIndex = _config.Tabs.Count - 1;
            BuildTabs();
            RefreshCurrentView();
            _onConfigChanged();
        };

        var addVirtualItem = new MenuFlyoutItem { Text = "New Virtual Group Tab" };
        addVirtualItem.Click += (_, _) =>
        {
            _config.Tabs.Add(new TabConfig
            {
                Title = $"Group {_config.Tabs.Count + 1}",
                TabType = TabType.VirtualGroup
            });
            _config.ActiveTabIndex = _config.Tabs.Count - 1;
            BuildTabs();
            RefreshCurrentView();
            _onConfigChanged();
        };

        menu.Items.Add(addFolderItem);
        menu.Items.Add(addVirtualItem);
        menu.ShowAt(AddTabButton);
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
        var snapped = _snapPosition(this, _dragStartWindowPos.X + dx, _dragStartWindowPos.Y + dy);
        AppWindow.Move(snapped);
    }

    private void HeaderBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        HeaderBar.ReleasePointerCapture(e.Pointer);
    }

    private void ResizeGrip_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_config.IsLocked || sender is not Border grip || grip.Tag is not string tag) return;
        SetResizeCursor(tag);
    }

    private void ResizeGrip_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_config.IsLocked || sender is not Border grip || grip.Tag is not string tag) return;
        if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;

        _isResizingEdge = true;
        _resizeEdgeTag = tag;
        GetCursorPos(out _resizeStartCursor);
        _resizeStartBounds = new RectInt32(
            AppWindow.Position.X,
            AppWindow.Position.Y,
            AppWindow.Size.Width,
            AppWindow.Size.Height);
        grip.CapturePointer(e.Pointer);
        SetResizeCursor(tag);
        e.Handled = true;
    }

    private void ResizeGrip_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border hoverGrip && hoverGrip.Tag is string hoverTag && !_config.IsLocked)
        {
            SetResizeCursor(hoverTag);
        }

        if (!_isResizingEdge) return;
        GetCursorPos(out var cur);
        var dx = cur.X - _resizeStartCursor.X;
        var dy = cur.Y - _resizeStartCursor.Y;

        var x = _resizeStartBounds.X;
        var y = _resizeStartBounds.Y;
        var w = _resizeStartBounds.Width;
        var h = _resizeStartBounds.Height;
        const int minW = 200;
        const int minH = 120;

        if (_resizeEdgeTag.Contains('R')) w = Math.Max(minW, _resizeStartBounds.Width + dx);
        if (_resizeEdgeTag.Contains('B')) h = Math.Max(minH, _resizeStartBounds.Height + dy);
        if (_resizeEdgeTag.Contains('L'))
        {
            var newW = Math.Max(minW, _resizeStartBounds.Width - dx);
            x = _resizeStartBounds.X + (_resizeStartBounds.Width - newW);
            w = newW;
        }
        if (_resizeEdgeTag.Contains('T'))
        {
            var newH = Math.Max(minH, _resizeStartBounds.Height - dy);
            y = _resizeStartBounds.Y + (_resizeStartBounds.Height - newH);
            h = newH;
        }

        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        e.Handled = true;
    }

    private void ResizeGrip_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingEdge) return;
        _isResizingEdge = false;
        if (sender is Border grip) grip.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private static void SetResizeCursor(string tag)
    {
        var idc = tag switch
        {
            "L" or "R" => 32644,         // IDC_SIZEWE
            "T" or "B" => 32645,         // IDC_SIZENS
            "TL" or "BR" => 32642,       // IDC_SIZENWSE
            "TR" or "BL" => 32643,       // IDC_SIZENESW
            _ => 32512                   // IDC_ARROW
        };
        var hCursor = LoadCursor(IntPtr.Zero, new IntPtr(idc));
        if (hCursor != IntPtr.Zero) SetCursor(hCursor);
    }

    private void RollUpButton_Click(object sender, RoutedEventArgs e)
    {
        _config.IsRolledUp = !_config.IsRolledUp;
        _hoverExpanded = false;
        var newHeight = _config.IsRolledUp ? GetCollapsedPixelHeight() : (int)Math.Max(_expandedHeight, 120);
        SetRolledUpVisualState(_config.IsRolledUp);
        AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, newHeight));
        _onConfigChanged();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsFlyout is null || _panelSettingsControl is null)
        {
            _settingsFlyout = new Flyout
            {
                ShouldConstrainToRootBounds = false
            };
            _settingsFlyout.Opened += (_, _) => _isSettingsFlyoutOpen = true;
            _settingsFlyout.Closed += (_, _) => _isSettingsFlyoutOpen = false;

            _panelSettingsControl = new PanelSettingsFlyout(
                _config,
                _presetService,
                _hwnd,
                onAppearanceChanged: () =>
                {
                    ApplyStyle();
                    _onConfigChanged();
                },
                onItemsChanged: () =>
                {
                    RefreshCurrentView();
                    _onConfigChanged();
                },
                onBehaviorChanged: () =>
                {
                    if (AppWindow.Presenter is OverlappedPresenter p) p.IsResizable = !_config.IsLocked;
                    _win32Helper.PinToBottom = !_config.BringToFront;
                    _win32Helper.AllowEdgeResize = !_config.IsLocked;
                    if (!_config.ShowFilePreview) HidePreview();
                    _onConfigChanged();
                },
                onApplyStyleToAll: style => _onApplyStyleToAll(style),
                onDeletePanel: () =>
                {
                    _settingsFlyout.Hide();
                    _onDeletePanel(this);
                });

            _settingsFlyout.Content = _panelSettingsControl;
        }
        else
        {
            _panelSettingsControl.RefreshFromConfig();
        }

        _settingsFlyout.ShowAt(SettingsButton);
    }

    private void ItemsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_config.ShowFilePreview || ItemsGrid.SelectedItem is not FrameItemViewModel vm)
        {
            HidePreview();
            return;
        }

        _ = UpdatePreviewAsync(vm);
    }

    private void ClosePreviewButton_Click(object sender, RoutedEventArgs e) => HidePreview();

    private void HidePreview()
    {
        _previewCts?.Cancel();
        _activeMesh3D = null;
        PreviewMedia.MediaPlayer?.Pause();
        PreviewMedia.Source = null;
        PreviewImage.Source = null;
        PreviewTextBlock.Text = string.Empty;
        PreviewPane.Visibility = Visibility.Collapsed;
    }

    private void Preview3D_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_activeMesh3D is null) return;
        if (!e.GetCurrentPoint(PreviewImage).Properties.IsLeftButtonPressed) return;
        _isOrbiting3D = true;
        _orbitStartPt = e.GetCurrentPoint(PreviewImage).Position;
        PreviewImage.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Preview3D_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isOrbiting3D || _activeMesh3D is null) return;
        var pt = e.GetCurrentPoint(PreviewImage).Position;
        var dx = (float)(pt.X - _orbitStartPt.X);
        var dy = (float)(pt.Y - _orbitStartPt.Y);
        _orbitStartPt = pt;
        _meshYaw += dx * 0.015f;
        _meshPitch += dy * 0.015f;
        PreviewImage.Source = Model3DPreviewService.RenderToBitmap(_activeMesh3D, 260, 140, _meshYaw, _meshPitch, _meshZoom);
        e.Handled = true;
    }

    private void Preview3D_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isOrbiting3D) return;
        _isOrbiting3D = false;
        PreviewImage.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void Preview3D_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_activeMesh3D is null) return;
        var delta = e.GetCurrentPoint(PreviewImage).Properties.MouseWheelDelta;
        _meshZoom = Math.Clamp(_meshZoom + (delta > 0 ? 0.15f : -0.15f), 0.35f, 4.0f);
        PreviewImage.Source = Model3DPreviewService.RenderToBitmap(_activeMesh3D, 260, 140, _meshYaw, _meshPitch, _meshZoom);
        e.Handled = true;
    }

    private async Task UpdatePreviewAsync(FrameItemViewModel vm)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;

        var path = vm.Path;
        if (string.IsNullOrWhiteSpace(path) || vm.IsFolder || Directory.Exists(path) || !File.Exists(path))
        {
            HidePreview();
            return;
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        PreviewTitleText.Text = Path.GetFileName(path);

        if (Model3DPreviewService.IsModel3DExtension(ext))
        {
            PreviewTextScroll.Visibility = Visibility.Collapsed;
            PreviewMedia.Visibility = Visibility.Collapsed;
            PreviewMedia.Source = null;
            PreviewImage.Visibility = Visibility.Visible;
            PreviewPane.Visibility = Visibility.Visible;

            try
            {
                var mesh = await Task.Run(() => _model3DService.LoadMesh(path), ct);
                if (ct.IsCancellationRequested || mesh is null)
                {
                    if (!ct.IsCancellationRequested) HidePreview();
                    return;
                }
                _activeMesh3D = mesh;
                _meshYaw = 0.6f;
                _meshPitch = 0.4f;
                _meshZoom = 1.0f;
                PreviewTitleText.Text = $"{Path.GetFileName(path)} ({mesh.OriginalTriangleCount:N0} tris — drag to orbit)";
                PreviewImage.Source = Model3DPreviewService.RenderToBitmap(mesh, 260, 140, _meshYaw, _meshPitch, _meshZoom);
            }
            catch
            {
                HidePreview();
            }
            return;
        }

        _activeMesh3D = null;

        if (IsImageExtension(ext))
        {
            PreviewTextScroll.Visibility = Visibility.Collapsed;
            PreviewMedia.Visibility = Visibility.Collapsed;
            PreviewMedia.Source = null;
            PreviewImage.Visibility = Visibility.Visible;
            PreviewPane.Visibility = Visibility.Visible;

            try
            {
                using var fs = File.OpenRead(path);
                using var ras = fs.AsRandomAccessStream();
                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(ras);
                if (!ct.IsCancellationRequested) PreviewImage.Source = bmp;
            }
            catch
            {
                HidePreview();
            }
            return;
        }

        if (IsVideoExtension(ext))
        {
            PreviewTextScroll.Visibility = Visibility.Collapsed;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
            PreviewMedia.Visibility = Visibility.Visible;
            PreviewPane.Visibility = Visibility.Visible;

            try
            {
                PreviewMedia.Source = MediaSource.CreateFromUri(new Uri(path));
            }
            catch
            {
                HidePreview();
            }
            return;
        }

        if (IsTextExtension(ext))
        {
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
            PreviewMedia.Visibility = Visibility.Collapsed;
            PreviewMedia.Source = null;
            PreviewTextScroll.Visibility = Visibility.Visible;
            PreviewPane.Visibility = Visibility.Visible;

            try
            {
                var content = await Task.Run(() =>
                {
                    using var sr = new StreamReader(path);
                    var buffer = new char[16384];
                    var read = sr.Read(buffer, 0, buffer.Length);
                    return new string(buffer, 0, read);
                }, ct);

                if (!ct.IsCancellationRequested) PreviewTextBlock.Text = content;
            }
            catch
            {
                HidePreview();
            }
            return;
        }

        HidePreview();
    }

    private static bool IsImageExtension(string ext) =>
        ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico";

    private static bool IsVideoExtension(string ext) =>
        ext is ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".wmv" or ".m4v";

    private static bool IsTextExtension(string ext) =>
        ext is ".txt" or ".md" or ".json" or ".xml" or ".yaml" or ".yml" or ".ini" or ".cfg" or ".conf"
            or ".log" or ".csv" or ".tsv" or ".cs" or ".csproj" or ".sln" or ".xaml" or ".py" or ".js"
            or ".ts" or ".jsx" or ".tsx" or ".html" or ".htm" or ".css" or ".scss" or ".sql" or ".sh"
            or ".ps1" or ".bat" or ".cmd" or ".c" or ".cpp" or ".h" or ".hpp" or ".rs" or ".go" or ".java";

    private void ItemsGrid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not FrameItemViewModel vm || string.IsNullOrWhiteSpace(vm.Path))
            return;

        var tab = GetActiveTab();
        if (tab is not null && _config.SubfolderNavMode == SubfolderNavMode.NavigateInTab)
        {
            string? folderTarget = null;
            if (vm.IsFolder || Directory.Exists(vm.Path))
            {
                folderTarget = vm.Path;
            }
            else
            {
                var resolved = DragDropService.TryResolveShortcutTarget(vm.Path);
                if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
                {
                    folderTarget = resolved;
                }
            }

            if (!string.IsNullOrWhiteSpace(folderTarget))
            {
                if (SearchBar.Visibility == Visibility.Visible)
                {
                    SearchBox.Text = string.Empty;
                    SearchBar.Visibility = Visibility.Collapsed;
                }
                NavigateTo(folderTarget);
                return;
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo(vm.Path) { UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures
        }
    }

    private void ItemsGrid_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FrameItemViewModel vm &&
            !string.IsNullOrWhiteSpace(vm.Path))
        {
            ItemsGrid.SelectedItem = vm;
            GetCursorPos(out var pt);
            _shellService.ShowContextMenu(_hwnd, vm.Path, pt.X, pt.Y);
        }
    }

    #endregion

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

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr hCursor);
}

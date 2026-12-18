using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DeskOrganizer.Interop;
using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Forms = System.Windows.Forms;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaPoint = System.Windows.Point;
using WpfButton = System.Windows.Controls.Button;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfImage = System.Windows.Controls.Image;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfDataObject = System.Windows.DataObject;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragDrop = System.Windows.DragDrop;

namespace DeskOrganizer.Views;

public partial class FrameWindow : Window
{
    private sealed class TabNavState
    {
        public string? CurrentPath { get; set; }
        public Stack<string?> Back { get; } = new();
        public Stack<string?> Forward { get; } = new();
    }

    private readonly PanelConfig _config;
    private readonly WpfShellService _shell;
    private readonly WpfSearchService _search;
    private readonly WpfModel3DService _model3d;
    private readonly PresetService _presets;
    private readonly VirtualDesktopService _virtualDesktop;
    private readonly Func<FrameWindow, double, double, (double X, double Y)> _snap;
    private readonly Action<PanelStyleConfig> _applyAll;
    private readonly Action<FrameWindow> _deletePanel;
    private readonly Action _save;

    private readonly Dictionary<string, TabNavState> _navStates = new();
    private readonly FolderWatcherService _watcher;
    private WpfWindowHelper? _winHelper;
    private IntPtr _hwnd;
    private PanelSettingsWindow? _settingsWin;
    private bool _hoverExpanded;
    private double _expandedHeight;
    private List<FrameItem> _currentItems = [];
    private string? _selectedPath;
    private string? _draggedPath;
    private CancellationTokenSource? _searchCts;
    private WpfModel3DService.MeshData? _mesh3d;
    private float _yaw = 0.6f, _pitch = 0.4f, _zoom = 1.0f;
    private bool _orbiting;
    private MediaPoint _orbitPt;

    public FrameWindow(
        PanelConfig config, WpfShellService shell, WpfSearchService search,
        WpfModel3DService model3d, PresetService presets, VirtualDesktopService virtualDesktop,
        Func<FrameWindow, double, double, (double, double)> snap,
        Action<PanelStyleConfig> applyAll, Action<FrameWindow> deletePanel, Action save)
    {
        _config = config; _shell = shell; _search = search; _model3d = model3d;
        _presets = presets; _virtualDesktop = virtualDesktop;
        _snap = snap; _applyAll = applyAll; _deletePanel = deletePanel; _save = save;
        _expandedHeight = config.Height;

        InitializeComponent();
        Left = config.X; Top = config.Y; Width = config.Width;
        Height = config.IsRolledUp ? GetCollapsedHeight() : config.Height;

        _watcher = new FolderWatcherService(() => Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrWhiteSpace(SearchBox.Text)) LoadActiveTab();
        }));

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            _winHelper = new WpfWindowHelper(_hwnd) { PinToBottom = !config.BringToFront };
            _winHelper.HorizontalWheel += delta => Dispatcher.Invoke(() =>
            {
                if (TabStripRow.IsMouseOver)
                {
                    TabStripScroll.ScrollToHorizontalOffset(TabStripScroll.HorizontalOffset + delta * 0.5);
                }
                else
                {
                    var target = ItemsScroll.Visibility == Visibility.Visible ? ItemsScroll : FreeformScroll;
                    target.ScrollToHorizontalOffset(target.HorizontalOffset + delta * 0.5);
                }
            });
            if (!string.IsNullOrWhiteSpace(_config.VirtualDesktopId) && Guid.TryParse(_config.VirtualDesktopId, out var vd))
                _virtualDesktop.MoveWindowToDesktop(_hwnd, vd);
        };

        LocationChanged += (_, _) => { _config.X = Left; _config.Y = Top; _save(); };
        SizeChanged += (_, _) => { if (!_config.IsRolledUp && !_hoverExpanded) { _config.Width = Width; _config.Height = Height; _expandedHeight = Height; _save(); } };
        Closed += (_, _) => { _settingsWin?.Close(); _watcher.Dispose(); _winHelper?.Dispose(); };

        ApplyStyle();
        SetRolledUpVisual(_config.IsRolledUp, animate: false);
        BuildTabs();
        LoadActiveTab();
    }

    public PanelConfig Config => _config;
    public void SetPeek(bool peek) => _winHelper?.SetPeek(peek);

    private double GetCollapsedHeight() => 42 + (_config.Style.BorderThickness * 2) + (_config.Style.ShadowEnabled ? 20 : 0);

    public void ApplyStyle()
    {
        var s = _config.Style;
        TitleText.Text = _config.Title;
        TitleText.Foreground = new SolidColorBrush(ParseColor(s.TitleColor, 1));
        TitleText.HorizontalAlignment = s.TitleAlignment switch
        {
            TitleAlignment.Center => System.Windows.HorizontalAlignment.Center,
            TitleAlignment.Right => System.Windows.HorizontalAlignment.Right,
            _ => System.Windows.HorizontalAlignment.Left
        };

        var outBrush = new SolidColorBrush(ParseColor(s.TextOutlineColor, 1));
        var outVis = s.TextOutlineEnabled ? Visibility.Visible : Visibility.Collapsed;
        var t = Math.Clamp(s.TextOutlineThickness, 0.5, 4);
        TitleOutL.Foreground = outBrush; TitleOutL.Visibility = outVis; TitleOutL.Margin = new Thickness(-t, 0, t, 0);
        TitleOutR.Foreground = outBrush; TitleOutR.Visibility = outVis; TitleOutR.Margin = new Thickness(t, 0, -t, 0);
        TitleOutT.Foreground = outBrush; TitleOutT.Visibility = outVis; TitleOutT.Margin = new Thickness(0, -t, 0, t);
        TitleOutB.Foreground = outBrush; TitleOutB.Visibility = outVis; TitleOutB.Margin = new Thickness(0, t, 0, -t);

        RootGrid.Margin = new Thickness(s.ShadowEnabled ? 10 : 0);
        PanelBorder.Background = new SolidColorBrush(ParseColor(s.InfillColor, s.InfillOpacity));
        HeaderBar.Background = new SolidColorBrush(ParseColor(s.HeaderColor, s.HeaderOpacity));
        TabStripRow.Background = new SolidColorBrush(ParseColor(s.TabStripColor, s.TabStripOpacity));
        PanelBorder.BorderBrush = new SolidColorBrush(ParseColor(s.BorderColor, 1));
        PanelBorder.BorderThickness = new Thickness(s.BorderThickness);
        PanelBorder.CornerRadius = new CornerRadius(s.CornerRadius);
        ShadowLayer.CornerRadius = new CornerRadius(s.CornerRadius);
        ShadowLayer.Visibility = s.ShadowEnabled ? Visibility.Visible : Visibility.Collapsed;

        PanelShadow.Color = ParseColor(s.ShadowColor, 1);
        PanelShadow.Opacity = s.ShadowEnabled ? Math.Clamp(s.ShadowOpacity, 0, 1) : 0;
        PanelShadow.BlurRadius = Math.Clamp(s.ShadowBlurRadius, 0, 48);
        PanelShadow.ShadowDepth = Math.Abs(s.ShadowOffsetY);
        PanelShadow.Direction = s.ShadowOffsetY >= 0 ? 270 : 90;

        if (!string.IsNullOrWhiteSpace(s.BackgroundImagePath) && File.Exists(s.BackgroundImagePath))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(s.BackgroundImagePath);
                bi.EndInit();
                BgImage.Source = bi;
                BgImage.Opacity = s.ImageOpacity;
                BgImage.Stretch = s.ImageStretch switch
                {
                    BackgroundImageStretch.Uniform => Stretch.Uniform,
                    BackgroundImageStretch.Fill => Stretch.Fill,
                    BackgroundImageStretch.None => Stretch.None,
                    _ => Stretch.UniformToFill
                };
                BgImage.Visibility = Visibility.Visible;
            }
            catch { BgImage.Visibility = Visibility.Collapsed; }
        }
        else BgImage.Visibility = Visibility.Collapsed;

        UpdateTabStyles();
        RenderItems(_currentItems, null);
    }

    private TabConfig? ActiveTab => _config.Tabs.Count == 0 ? null : _config.Tabs[Math.Clamp(_config.ActiveTabIndex, 0, _config.Tabs.Count - 1)];

    private TabNavState GetNav(TabConfig tab)
    {
        if (!_navStates.TryGetValue(tab.TabId, out var st)) _navStates[tab.TabId] = st = new TabNavState();
        return st;
    }

    private void NavigateTo(string? target)
    {
        var tab = ActiveTab; if (tab is null) return;
        var nav = GetNav(tab);
        if (string.Equals(nav.CurrentPath, target, StringComparison.OrdinalIgnoreCase)) return;

        if (string.IsNullOrWhiteSpace(target) && !_config.KeepForwardHistoryAtRoot)
        {
            nav.Back.Clear(); nav.Forward.Clear(); nav.CurrentPath = null;
            LoadActiveTab(); return;
        }
        nav.Back.Push(nav.CurrentPath); nav.Forward.Clear(); nav.CurrentPath = target;
        LoadActiveTab();
    }

    private void GoBack()
    {
        var tab = ActiveTab; if (tab is null) return;
        var nav = GetNav(tab); if (nav.Back.Count == 0) return;
        var next = nav.Back.Pop();
        if (string.IsNullOrWhiteSpace(next) && !_config.KeepForwardHistoryAtRoot) { nav.Back.Clear(); nav.Forward.Clear(); }
        else nav.Forward.Push(nav.CurrentPath);
        nav.CurrentPath = next;
        LoadActiveTab();
    }

    private void GoForward()
    {
        var tab = ActiveTab; if (tab is null) return;
        var nav = GetNav(tab); if (nav.Forward.Count == 0) return;
        nav.Back.Push(nav.CurrentPath); nav.CurrentPath = nav.Forward.Pop();
        LoadActiveTab();
    }

    private void BuildTabs()
    {
        TabStripPanel.Children.Clear();
        for (var i = 0; i < _config.Tabs.Count; i++)
        {
            var tab = _config.Tabs[i]; var idx = i;
            var btn = new WpfButton
            {
                Content = tab.Title,
                Style = (Style)System.Windows.Application.Current.Resources["FlatIconBtn"],
                FontSize = 12,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 4, 0),
                BorderThickness = new Thickness(0),
                AllowDrop = true
            };
            btn.Click += (_, _) =>
            {
                if (idx == _config.ActiveTabIndex)
                {
                    if (!string.IsNullOrWhiteSpace(GetNav(tab).CurrentPath)) NavigateTo(null);
                    return;
                }
                _config.ActiveTabIndex = idx;
                UpdateTabStyles();
                RefreshView();
                _save();
            };
            btn.MouseRightButtonUp += (_, e) => { e.Handled = true; ShowTabMenu(btn, tab, idx); };
            btn.DragOver += (_, e) => { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { e.Effects = WpfDragDropEffects.Move; e.Handled = true; } };
            btn.Drop += (_, e) =>
            {
                if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
                {
                    var copy = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
                    var lnk = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
                    if (WpfShellService.DropPathsIntoTab(tab, null, files, copy, lnk)) { _save(); if (idx == _config.ActiveTabIndex) RefreshView(); }
                }
                e.Handled = true;
            };
            TabStripPanel.Children.Add(btn);
        }
        UpdateTabStyles();
    }

    private void UpdateTabStyles()
    {
        var activeBg = ParseColor(_config.Style.ActiveTabColor, 0.35);
        var txt = ParseColor(_config.Style.TabTextColor, 1);
        var dim = MediaColor.FromArgb(190, txt.R, txt.G, txt.B);
        for (var i = 0; i < TabStripPanel.Children.Count; i++)
        {
            if (TabStripPanel.Children[i] is WpfButton b)
            {
                var act = i == _config.ActiveTabIndex;
                b.Background = new SolidColorBrush(act ? activeBg : Colors.Transparent);
                b.Foreground = new SolidColorBrush(act ? txt : dim);
            }
        }
    }

    private void ShowTabMenu(WpfButton anchor, TabConfig tab, int idx)
    {
        var menu = new WpfContextMenu();
        var rename = new WpfMenuItem { Header = "Rename Tab..." };
        rename.Click += (_, _) =>
        {
            var dlg = new Window { Title = "Rename Tab", Width = 300, Height = 125, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
            var tb = new WpfTextBox { Text = tab.Title, Margin = new Thickness(12) };
            var ok = new WpfButton { Content = "Save", Width = 80, Margin = new Thickness(12, 0, 12, 12), HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            ok.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(tb.Text)) { tab.Title = tb.Text.Trim(); BuildTabs(); _save(); } dlg.Close(); };
            var sp = new StackPanel(); sp.Children.Add(tb); sp.Children.Add(ok); dlg.Content = sp; dlg.ShowDialog();
        };
        var del = new WpfMenuItem { Header = "Delete Tab", IsEnabled = _config.Tabs.Count > 1 };
        del.Click += (_, _) =>
        {
            if (_config.Tabs.Count <= 1) return;
            _navStates.Remove(tab.TabId);
            _config.Tabs.RemoveAt(idx);
            _config.ActiveTabIndex = Math.Clamp(_config.ActiveTabIndex, 0, _config.Tabs.Count - 1);
            BuildTabs(); RefreshView(); _save();
        };
        var sortSub = new WpfMenuItem { Header = "Sort Tab" };
        PopulateSortMenu(sortSub, tab);
        menu.Items.Add(sortSub);
        menu.Items.Add(rename); menu.Items.Add(del);
        anchor.ContextMenu = menu; menu.IsOpen = true;
    }

    private void SortBtn_Click(object s, RoutedEventArgs e)
    {
        var tab = ActiveTab; if (tab is null) return;
        var menu = new WpfContextMenu();
        PopulateSortMenu(menu, tab);
        SortBtn.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void PopulateSortMenu(ItemsControl container, TabConfig tab)
    {
        (string Label, TabSortMode Mode)[] opts =
        [
            ("Off (Restore Saved Arrangement)", TabSortMode.None),
            ("Name (A–Z)", TabSortMode.NameAsc),
            ("Name (Z–A)", TabSortMode.NameDesc),
            ("Date Created (Newest First)", TabSortMode.DateCreated),
            ("Date Modified (Newest First)", TabSortMode.DateModified),
            ("File Size (Largest First)", TabSortMode.Size),
            ("File Type", TabSortMode.FileType)
        ];

        foreach (var (label, mode) in opts)
        {
            var mi = new WpfMenuItem
            {
                Header = label,
                IsCheckable = true,
                IsChecked = tab.SortMode == mode
            };
            mi.Click += (_, _) =>
            {
                tab.SortMode = mode;
                _save();
                RefreshView();
            };
            container.Items.Add(mi);
        }
    }

    private static List<FrameItem> ApplyTabSort(List<FrameItem> items, TabSortMode mode) => mode switch
    {
        TabSortMode.NameAsc => items.OrderByDescending(x => x.IsFolder).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
        TabSortMode.NameDesc => items.OrderByDescending(x => x.IsFolder).ThenByDescending(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
        TabSortMode.DateCreated => items.OrderByDescending(GetCreatedUtc).ToList(),
        TabSortMode.DateModified => items.OrderByDescending(GetModifiedUtc).ToList(),
        TabSortMode.Size => items.OrderByDescending(x => x.IsFolder).ThenByDescending(GetFileSize).ToList(),
        TabSortMode.FileType => items.OrderByDescending(x => x.IsFolder).ThenBy(x => Path.GetExtension(x.Path), StringComparer.OrdinalIgnoreCase).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
        _ => items
    };

    private static DateTime GetCreatedUtc(FrameItem item)
    {
        try { return File.Exists(item.Path) ? File.GetCreationTimeUtc(item.Path) : Directory.Exists(item.Path) ? Directory.GetCreationTimeUtc(item.Path) : DateTime.MinValue; }
        catch { return DateTime.MinValue; }
    }

    private static DateTime GetModifiedUtc(FrameItem item)
    {
        try { return File.Exists(item.Path) ? File.GetLastWriteTimeUtc(item.Path) : Directory.Exists(item.Path) ? Directory.GetLastWriteTimeUtc(item.Path) : DateTime.MinValue; }
        catch { return DateTime.MinValue; }
    }

    private static long GetFileSize(FrameItem item)
    {
        try { return File.Exists(item.Path) ? new FileInfo(item.Path).Length : 0; }
        catch { return 0; }
    }

    private void RefreshView()
    {
        if (!string.IsNullOrWhiteSpace(SearchBox.Text)) _ = RunSearchAsync(SearchBox.Text);
        else LoadActiveTab();
    }

    private void LoadActiveTab()
    {
        var tab = ActiveTab;
        if (tab is null) { _watcher.Watch(null); BreadcrumbBar.Visibility = Visibility.Collapsed; RenderItems([], null); return; }
        var nav = GetNav(tab);

        if (tab.TabType == TabType.VirtualGroup && string.IsNullOrWhiteSpace(nav.CurrentPath))
        {
            _watcher.Watch(null);
            UpdateBreadcrumb(tab, nav);
            _currentItems = tab.SortMode != TabSortMode.None
                ? ApplyTabSort(tab.Items.ToList(), tab.SortMode)
                : tab.Items.OrderBy(x => x.SortOrder).ToList();
            RenderItems(_currentItems, null);
            return;
        }

        var folder = !string.IsNullOrWhiteSpace(nav.CurrentPath) && Directory.Exists(nav.CurrentPath) ? nav.CurrentPath : tab.FolderPath;
        if (!string.IsNullOrWhiteSpace(nav.CurrentPath) && !Directory.Exists(nav.CurrentPath)) { nav.CurrentPath = null; folder = tab.FolderPath; }
        UpdateBreadcrumb(tab, nav);

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) { _watcher.Watch(null); RenderItems([], null); return; }
        _watcher.Watch(folder);

        var items = new List<FrameItem>();
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var attrs = File.GetAttributes(entry);
                if (!_config.Style.ShowHiddenFiles && (attrs & FileAttributes.Hidden) != 0) continue;
                var isDir = (attrs & FileAttributes.Directory) != 0;
                var name = isDir || _config.Style.ShowFileExtensions ? Path.GetFileName(entry) : Path.GetFileNameWithoutExtension(entry);
                items.Add(new FrameItem { Path = entry, DisplayName = string.IsNullOrEmpty(name) ? Path.GetFileName(entry) : name, IsFolder = isDir });
            }
        }
        catch { }

        if (tab.SortMode != TabSortMode.None)
        {
            items = ApplyTabSort(items, tab.SortMode);
        }
        else if (tab.CustomFolderOrders.TryGetValue(folder, out var order) && order.Count > 0)
        {
            var rank = order.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i, StringComparer.OrdinalIgnoreCase);
            items = items.OrderBy(x => rank.TryGetValue(x.Path, out var r) ? r : int.MaxValue).ThenByDescending(x => x.IsFolder).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        }
        else
        {
            items = items.OrderByDescending(x => x.IsFolder).ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        }
        _currentItems = items;
        RenderItems(items, null);
    }

    private void UpdateBreadcrumb(TabConfig tab, TabNavState nav)
    {
        var hasPath = !string.IsNullOrWhiteSpace(nav.CurrentPath);
        var hasHist = nav.Back.Count > 0 || nav.Forward.Count > 0;
        if (!hasPath && !hasHist) { BreadcrumbBar.Visibility = Visibility.Collapsed; return; }

        BreadcrumbBar.Visibility = Visibility.Visible;
        BackBtn.IsEnabled = nav.Back.Count > 0;
        ForwardBtn.IsEnabled = nav.Forward.Count > 0;
        RootBtn.IsEnabled = hasPath;

        BreadcrumbPanel.Children.Clear();
        AddCrumb(tab.Title, null, !hasPath);
        if (hasPath)
        {
            var cur = nav.CurrentPath!;
            if (tab.TabType == TabType.FolderPortal && !string.IsNullOrWhiteSpace(tab.FolderPath) && cur.StartsWith(tab.FolderPath, StringComparison.OrdinalIgnoreCase))
            {
                var rel = Path.GetRelativePath(tab.FolderPath, cur);
                var parts = rel.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                var run = tab.FolderPath;
                for (var i = 0; i < parts.Length; i++)
                {
                    run = Path.Combine(run, parts[i]); var t = run;
                    BreadcrumbPanel.Children.Add(new TextBlock { Text = " › ", Foreground = new SolidColorBrush(MediaColor.FromArgb(160, 226, 232, 240)), VerticalAlignment = VerticalAlignment.Center });
                    AddCrumb(parts[i], t, i == parts.Length - 1);
                }
            }
            else
            {
                BreadcrumbPanel.Children.Add(new TextBlock { Text = " › ", Foreground = new SolidColorBrush(MediaColor.FromArgb(160, 226, 232, 240)), VerticalAlignment = VerticalAlignment.Center });
                AddCrumb(Path.GetFileName(cur), cur, true);
            }
        }
    }

    private void AddCrumb(string label, string? targetPath, bool current)
    {
        var b = new WpfButton
        {
            Content = label,
            Style = (Style)System.Windows.Application.Current.Resources["FlatIconBtn"],
            FontSize = 11.5, Padding = new Thickness(5, 1, 5, 1),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(current ? Colors.White : MediaColor.FromArgb(210, 226, 232, 240)),
            IsEnabled = !current, AllowDrop = !current
        };
        if (!current)
        {
            b.Click += (_, _) => NavigateTo(targetPath);
            b.DragOver += (_, e) => { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { e.Effects = WpfDragDropEffects.Move; e.Handled = true; } };
            b.Drop += (_, e) =>
            {
                var tab = ActiveTab; var dest = targetPath ?? tab?.FolderPath;
                if (tab is not null && !string.IsNullOrWhiteSpace(dest) && e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
                {
                    WpfShellService.DropPathsIntoTab(new TabConfig { TabType = TabType.FolderPortal, FolderPath = dest }, dest, files, false, false);
                    RefreshView(); _save();
                }
                e.Handled = true;
            };
        }
        BreadcrumbPanel.Children.Add(b);
    }

    private void RenderItems(List<FrameItem> items, Dictionary<string, string?>? subtitles)
    {
        var s = _config.Style;
        var activeTab = ActiveTab;
        var isFree = s.IconArrangement != IconArrangementMode.TopLeft &&
                     (activeTab?.SortMode ?? TabSortMode.None) == TabSortMode.None;
        ItemsScroll.Visibility = isFree ? Visibility.Collapsed : Visibility.Visible;
        FreeformScroll.Visibility = isFree ? Visibility.Visible : Visibility.Collapsed;

        ItemsWrap.Children.Clear();
        FreeformCanvas.Children.Clear();

        var lblBrush = new SolidColorBrush(ParseColor(s.LabelColor, 1));
        var outBrush = new SolidColorBrush(ParseColor(s.TextOutlineColor, 1));
        var iconSz = Math.Max(16, s.IconSize);
        var fontSz = Math.Max(6, s.FontSize);
        var tileW = Math.Max(86, iconSz + 28);
        var tab = ActiveTab;
        const double cellW = 96, cellH = 108;
        var cols = Math.Max(1, (int)((Math.Max(Width, 240) - 36) / cellW));
        double maxRight = 360, maxBottom = 260;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var sub = subtitles is not null && subtitles.TryGetValue(item.Path, out var sv) ? sv : null;
            var tile = BuildTile(item, sub, iconSz, fontSz, tileW, lblBrush, outBrush, s.TextOutlineEnabled, s.TextOutlineThickness);

            if (isFree && tab is not null)
            {
                double x, y;
                if (tab.FreeformPositions.TryGetValue(item.Path, out var pos)) { x = pos.X; y = pos.Y; }
                else { x = (i % cols) * cellW + 8; y = (i / cols) * cellH + 8; }
                Canvas.SetLeft(tile, x); Canvas.SetTop(tile, y);
                maxRight = Math.Max(maxRight, x + tileW + 120);
                maxBottom = Math.Max(maxBottom, y + iconSz + fontSz * 3.5 + 120);

                bool dragging = false; MediaPoint startPt = default; double sx = x, sy = y;
                tile.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2) { OpenItem(item); return; }
                    SelectItem(item);
                    dragging = true; startPt = e.GetPosition(FreeformCanvas); sx = Canvas.GetLeft(tile); sy = Canvas.GetTop(tile);
                    tile.CaptureMouse();
                };
                tile.PreviewMouseMove += (_, e) =>
                {
                    if (!dragging) return;
                    var p = e.GetPosition(FreeformCanvas);
                    var nx = Math.Max(0, sx + p.X - startPt.X);
                    var ny = Math.Max(0, sy + p.Y - startPt.Y);
                    Canvas.SetLeft(tile, nx);
                    Canvas.SetTop(tile, ny);

                    var neededW = nx + tileW + 120;
                    var neededH = ny + iconSz + fontSz * 3.5 + 120;
                    if (double.IsNaN(FreeformCanvas.Width) || neededW > FreeformCanvas.Width)
                        FreeformCanvas.Width = neededW;
                    if (double.IsNaN(FreeformCanvas.Height) || neededH > FreeformCanvas.Height)
                        FreeformCanvas.Height = neededH;

                    var vp = e.GetPosition(FreeformScroll);
                    if (vp.Y > FreeformScroll.ViewportHeight - 24)
                        FreeformScroll.ScrollToVerticalOffset(FreeformScroll.VerticalOffset + 12);
                    else if (vp.Y < 16)
                        FreeformScroll.ScrollToVerticalOffset(Math.Max(0, FreeformScroll.VerticalOffset - 12));
                    if (vp.X > FreeformScroll.ViewportWidth - 24)
                        FreeformScroll.ScrollToHorizontalOffset(FreeformScroll.HorizontalOffset + 12);
                    else if (vp.X < 16)
                        FreeformScroll.ScrollToHorizontalOffset(Math.Max(0, FreeformScroll.HorizontalOffset - 12));
                };
                tile.PreviewMouseLeftButtonUp += (_, _) =>
                {
                    if (!dragging) return; dragging = false; tile.ReleaseMouseCapture();
                    var fx = Canvas.GetLeft(tile); var fy = Canvas.GetTop(tile);
                    if (s.IconArrangement == IconArrangementMode.SnapToGrid)
                    {
                        fx = Math.Round(fx / cellW) * cellW + 8;
                        fy = Math.Round(fy / cellH) * cellH + 8;
                        Canvas.SetLeft(tile, fx); Canvas.SetTop(tile, fy);
                    }
                    tab.FreeformPositions[item.Path] = new ItemPosition { X = fx, Y = fy };
                    FreeformCanvas.Width = Math.Max(FreeformCanvas.Width, fx + tileW + 120);
                    FreeformCanvas.Height = Math.Max(FreeformCanvas.Height, fy + iconSz + fontSz * 3.5 + 120);
                    _save();
                };
                FreeformCanvas.Children.Add(tile);
            }
            else
            {
                ItemsWrap.Children.Add(tile);
            }
        }

        if (isFree)
        {
            FreeformCanvas.Width = maxRight;
            FreeformCanvas.Height = maxBottom;
        }
    }

    private Border BuildTile(FrameItem item, string? subtitle, double iconSz, double fontSz, double tileW, MediaBrush lblBrush, MediaBrush outBrush, bool outlineOn, double outlineThick)
    {
        var border = new Border
        {
            Width = tileW, Padding = new Thickness(5), Margin = new Thickness(Math.Max(0, _config.Style.GridSpacing / 2)),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(string.Equals(_selectedPath, item.Path, StringComparison.OrdinalIgnoreCase)
                ? MediaColor.FromArgb(65, 56, 189, 248) : Colors.Transparent),
            AllowDrop = true, Tag = item
        };

        var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        var img = new WpfImage
        {
            Width = iconSz, Height = iconSz, Stretch = Stretch.Uniform,
            Source = _shell.GetIcon(item.Path, (int)Math.Clamp(iconSz * 2, 64, 256)),
            Opacity = Math.Clamp(_config.Style.IconOpacity, 0.0, 1.0)
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        sp.Children.Add(img);

        var labelGrid = new Grid { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        if (outlineOn)
        {
            var t = Math.Clamp(outlineThick, 0.5, 4);
            foreach (var (ox, oy) in new[] { (-t, 0d), (t, 0d), (0d, -t), (0d, t) })
            {
                labelGrid.Children.Add(new TextBlock
                {
                    Text = item.DisplayName, FontSize = fontSz, Foreground = outBrush,
                    TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(ox, oy, -ox, -oy), MaxHeight = fontSz * 3.1
                });
            }
        }
        labelGrid.Children.Add(new TextBlock
        {
            Text = item.DisplayName, FontSize = fontSz, Foreground = lblBrush,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = fontSz * 3.1
        });
        sp.Children.Add(labelGrid);

        if (!string.IsNullOrEmpty(subtitle))
        {
            sp.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 9.5, Foreground = new SolidColorBrush(MediaColor.FromArgb(200, 148, 163, 184)),
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        border.Child = sp;

        border.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { OpenItem(item); e.Handled = true; return; }
            SelectItem(item);
            _draggedPath = item.Path;
        };
        border.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && _draggedPath == item.Path && _config.Style.IconArrangement == IconArrangementMode.TopLeft)
            {
                var data = new WpfDataObject(System.Windows.DataFormats.FileDrop, new[] { item.Path });
                WpfDragDrop.DoDragDrop(border, data, WpfDragDropEffects.Move | WpfDragDropEffects.Copy);
                _draggedPath = null;
            }
        };
        border.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectItem(item);
            GetCursorPos(out var pt);
            _shell.ShowContextMenu(_hwnd, item.Path, pt.X, pt.Y);
        };
        border.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            var src = (e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[])?.FirstOrDefault();
            if (string.Equals(src, item.Path, StringComparison.OrdinalIgnoreCase)) return;
            if (item.IsFolder || Directory.Exists(item.Path))
            {
                border.Background = new SolidColorBrush(MediaColor.FromArgb(95, 56, 189, 248));
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
            }
        };
        border.DragLeave += (_, _) => border.Background = new SolidColorBrush(Colors.Transparent);
        border.Drop += (_, e) =>
        {
            border.Background = new SolidColorBrush(Colors.Transparent);
            if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
            var files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (files is null || files.Length == 0) return;

            if (item.IsFolder || Directory.Exists(item.Path))
            {
                WpfShellService.DropPathsIntoTab(new TabConfig { TabType = TabType.FolderPortal, FolderPath = item.Path }, item.Path, files,
                    Keyboard.Modifiers.HasFlag(ModifierKeys.Control), Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
                e.Handled = true; RefreshView(); _save();
            }
            else if (_draggedPath is not null && !string.Equals(_draggedPath, item.Path, StringComparison.OrdinalIgnoreCase))
            {
                ReorderItem(_draggedPath, item.Path);
                e.Handled = true;
            }
        };

        return border;
    }

    private void ReorderItem(string srcPath, string targetPath)
    {
        var tab = ActiveTab; if (tab is null) return;
        var si = _currentItems.FindIndex(x => string.Equals(x.Path, srcPath, StringComparison.OrdinalIgnoreCase));
        var ti = _currentItems.FindIndex(x => string.Equals(x.Path, targetPath, StringComparison.OrdinalIgnoreCase));
        if (si < 0 || ti < 0 || si == ti) return;
        var moved = _currentItems[si];
        _currentItems.RemoveAt(si);
        _currentItems.Insert(ti, moved);

        var nav = GetNav(tab);
        if (tab.TabType == TabType.VirtualGroup && string.IsNullOrWhiteSpace(nav.CurrentPath))
        {
            tab.Items.Clear();
            for (var i = 0; i < _currentItems.Count; i++) { _currentItems[i].SortOrder = i; tab.Items.Add(_currentItems[i]); }
        }
        else
        {
            var key = !string.IsNullOrWhiteSpace(nav.CurrentPath) ? nav.CurrentPath : tab.FolderPath;
            if (!string.IsNullOrWhiteSpace(key)) tab.CustomFolderOrders[key] = _currentItems.Select(x => x.Path).ToList();
        }
        _save();
        RenderItems(_currentItems, null);
    }

    private void SelectItem(FrameItem item)
    {
        _selectedPath = item.Path;
        if (_config.ShowFilePreview) ShowPreview(item);
        else HidePreview();
    }

    private void OpenItem(FrameItem item)
    {
        var tab = ActiveTab;
        if (tab is not null && _config.SubfolderNavMode == SubfolderNavMode.NavigateInTab)
        {
            string? folder = item.IsFolder || Directory.Exists(item.Path) ? item.Path : null;
            if (folder is null)
            {
                var resolved = WpfShellService.TryResolveShortcutTarget(item.Path);
                if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved)) folder = resolved;
            }
            if (folder is not null) { SearchBox.Text = ""; SearchBar.Visibility = Visibility.Collapsed; NavigateTo(folder); return; }
        }
        try { Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true }); } catch { }
    }

    private void ShowPreview(FrameItem item)
    {
        _mesh3d = null;
        if (item.IsFolder || !File.Exists(item.Path)) { HidePreview(); return; }
        var ext = Path.GetExtension(item.Path).ToLowerInvariant();
        PreviewTitle.Text = Path.GetFileName(item.Path);
        PreviewTextScroll.Visibility = Visibility.Collapsed;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewMedia.Visibility = Visibility.Collapsed;
        PreviewMedia.Stop();

        if (WpfModel3DService.Is3D(ext))
        {
            var mesh = _model3d.Load(item.Path);
            if (mesh is null) { HidePreview(); return; }
            _mesh3d = mesh; _yaw = 0.6f; _pitch = 0.4f; _zoom = 1f;
            PreviewTitle.Text = $"{Path.GetFileName(item.Path)} ({mesh.TotalTris:N0} tris — drag to orbit)";
            PreviewImage.Source = WpfModel3DService.Render(mesh, 260, 130, _yaw, _pitch, _zoom);
            PreviewImage.Visibility = Visibility.Visible; PreviewPane.Visibility = Visibility.Visible;
        }
        else if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico")
        {
            try
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(item.Path); bi.EndInit();
                PreviewImage.Source = bi; PreviewImage.Visibility = Visibility.Visible; PreviewPane.Visibility = Visibility.Visible;
            }
            catch { HidePreview(); }
        }
        else if (ext is ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".wmv")
        {
            PreviewMedia.Source = new Uri(item.Path); PreviewMedia.Visibility = Visibility.Visible; PreviewPane.Visibility = Visibility.Visible;
            PreviewMedia.Play();
        }
        else if (ext is ".txt" or ".md" or ".json" or ".xml" or ".cs" or ".xaml" or ".py" or ".js" or ".ts" or ".html" or ".css" or ".log" or ".yaml" or ".yml" or ".ini" or ".ps1" or ".bat" or ".csv")
        {
            try
            {
                using var sr = new StreamReader(item.Path); var buf = new char[16384]; var n = sr.Read(buf, 0, buf.Length);
                PreviewText.Text = new string(buf, 0, n); PreviewTextScroll.Visibility = Visibility.Visible; PreviewPane.Visibility = Visibility.Visible;
            }
            catch { HidePreview(); }
        }
        else HidePreview();
    }

    private void HidePreview()
    {
        _mesh3d = null;
        try { PreviewMedia.Stop(); } catch { }
        PreviewPane.Visibility = Visibility.Collapsed;
    }
    private void ClosePreview_Click(object s, RoutedEventArgs e) => HidePreview();

    private void Preview3D_Down(object s, MouseButtonEventArgs e) { if (_mesh3d is null) return; _orbiting = true; _orbitPt = e.GetPosition(PreviewImage); PreviewImage.CaptureMouse(); }
    private void Preview3D_Move(object s, System.Windows.Input.MouseEventArgs e) { if (!_orbiting || _mesh3d is null) return; var p = e.GetPosition(PreviewImage); _yaw += (float)(p.X - _orbitPt.X) * 0.015f; _pitch += (float)(p.Y - _orbitPt.Y) * 0.015f; _orbitPt = p; PreviewImage.Source = WpfModel3DService.Render(_mesh3d, 260, 130, _yaw, _pitch, _zoom); }
    private void Preview3D_Up(object s, MouseButtonEventArgs e) { _orbiting = false; PreviewImage.ReleaseMouseCapture(); }
    private void Preview3D_Wheel(object s, MouseWheelEventArgs e) { if (_mesh3d is null) return; _zoom = Math.Clamp(_zoom + (e.Delta > 0 ? 0.15f : -0.15f), 0.35f, 4f); PreviewImage.Source = WpfModel3DService.Render(_mesh3d, 260, 130, _yaw, _pitch, _zoom); e.Handled = true; }

    private void HeaderBar_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
    {
        if (_config.IsLocked || e.ChangedButton != MouseButton.Left) return;
        DragMove();
        var (sx, sy) = _snap(this, Left, Top);
        Left = sx; Top = sy;
    }

    private void RollUpBtn_Click(object s, RoutedEventArgs e)
    {
        _config.IsRolledUp = !_config.IsRolledUp; _hoverExpanded = false;
        SetRolledUpVisual(_config.IsRolledUp, animate: true);
        Height = _config.IsRolledUp ? GetCollapsedHeight() : Math.Max(_expandedHeight, 140);
        _save();
    }

    private void Window_MouseEnter(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (_config.RollUpOnHover && _config.IsRolledUp && !_hoverExpanded)
        {
            _hoverExpanded = true; SetRolledUpVisual(false, animate: true); Height = Math.Max(_expandedHeight, 140);
        }
    }

    private void Window_MouseLeave(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (_settingsWin is { IsVisible: true }) return;
        if (_hoverExpanded && _config.IsRolledUp)
        {
            _hoverExpanded = false; SetRolledUpVisual(true, animate: true); Height = GetCollapsedHeight();
        }
    }

    private void SetRolledUpVisual(bool collapsed, bool animate)
    {
        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        TabStripRow.Visibility = vis; ContentHost.Visibility = vis;
        if (collapsed) { SearchBar.Visibility = Visibility.Collapsed; BreadcrumbBar.Visibility = Visibility.Collapsed; }
        var target = collapsed ? 180.0 : 0.0;
        if (!animate) ChevronRotate.Angle = target;
        else ChevronRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void SettingsBtn_Click(object s, RoutedEventArgs e)
    {
        if (_settingsWin is null)
        {
            _settingsWin = new PanelSettingsWindow(
                _config, _presets,
                onStyleChanged: () => { ApplyStyle(); _save(); },
                onItemsChanged: () => { RefreshView(); _save(); },
                onBehaviorChanged: () => { _winHelper!.PinToBottom = !_config.BringToFront; ResizeMode = _config.IsLocked ? ResizeMode.NoResize : ResizeMode.CanResize; if (!_config.ShowFilePreview) HidePreview(); _save(); },
                onApplyAll: st => _applyAll(st),
                onDelete: () => { _settingsWin?.Close(); _deletePanel(this); });
            _settingsWin.Closed += (_, _) => _settingsWin = null;
        }
        else _settingsWin.RefreshFromConfig();
        var screen = Forms.Screen.FromHandle(_hwnd);
        var dpiScale = VisualTreeHelper.GetDpi(this);
        var waLeft = screen.WorkingArea.Left / dpiScale.DpiScaleX;
        var waTop = screen.WorkingArea.Top / dpiScale.DpiScaleY;
        var waRight = screen.WorkingArea.Right / dpiScale.DpiScaleX;
        var waBottom = screen.WorkingArea.Bottom / dpiScale.DpiScaleY;

        var winW = _settingsWin.ActualWidth > 0 ? _settingsWin.ActualWidth : _settingsWin.Width;
        var winH = _settingsWin.ActualHeight > 0 ? _settingsWin.ActualHeight : _settingsWin.Height;

        var targetLeft = Left + Width + 8;
        if (targetLeft + winW > waRight)
        {
            targetLeft = Left - winW - 8;
        }
        _settingsWin.Left = Math.Clamp(targetLeft, waLeft, Math.Max(waLeft, waRight - winW));
        _settingsWin.Top = Math.Clamp(Top, waTop, Math.Max(waTop, waBottom - winH));
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    private void AddTabBtn_Click(object s, RoutedEventArgs e)
    {
        var menu = new WpfContextMenu();
        var addF = new WpfMenuItem { Header = "New Folder Portal Tab..." };
        addF.Click += (_, _) =>
        {
            using var dlg = new Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() != Forms.DialogResult.OK) return;
            _config.Tabs.Add(new TabConfig { Title = Path.GetFileName(dlg.SelectedPath), TabType = TabType.FolderPortal, FolderPath = dlg.SelectedPath });
            _config.ActiveTabIndex = _config.Tabs.Count - 1; BuildTabs(); RefreshView(); _save();
        };
        var addV = new WpfMenuItem { Header = "New Virtual Group Tab" };
        addV.Click += (_, _) =>
        {
            _config.Tabs.Add(new TabConfig { Title = $"Group {_config.Tabs.Count + 1}", TabType = TabType.VirtualGroup });
            _config.ActiveTabIndex = _config.Tabs.Count - 1; BuildTabs(); RefreshView(); _save();
        };
        menu.Items.Add(addF); menu.Items.Add(addV); AddTabBtn.ContextMenu = menu; menu.IsOpen = true;
    }

    private void TabStrip_DragOver(object s, WpfDragEventArgs e) { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { e.Effects = WpfDragDropEffects.Link; e.Handled = true; } }
    private void TabStrip_Drop(object s, WpfDragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            var added = false;
            foreach (var f in files.Where(Directory.Exists))
            {
                _config.Tabs.Add(new TabConfig { Title = Path.GetFileName(f), TabType = TabType.FolderPortal, FolderPath = f });
                _config.ActiveTabIndex = _config.Tabs.Count - 1; added = true;
            }
            if (added) { BuildTabs(); RefreshView(); _save(); }
        }
        e.Handled = true;
    }

    private void ItemsArea_DragOver(object s, WpfDragEventArgs e) { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { e.Effects = WpfDragDropEffects.Copy | WpfDragDropEffects.Move; e.Handled = true; } }
    private void ItemsArea_Drop(object s, WpfDragEventArgs e)
    {
        var tab = ActiveTab; if (tab is null) return;
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            var nav = GetNav(tab);
            if (WpfShellService.DropPathsIntoTab(tab, nav.CurrentPath, files, Keyboard.Modifiers.HasFlag(ModifierKeys.Control), Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
            { RefreshView(); _save(); }
        }
        e.Handled = true;
    }

    private void SearchBtn_Click(object s, RoutedEventArgs e) { if (SearchBar.Visibility == Visibility.Visible) CloseSearch(); else { SearchBar.Visibility = Visibility.Visible; SearchBox.Focus(); } }
    private void CloseSearch_Click(object s, RoutedEventArgs e) => CloseSearch();
    private void CloseSearch() { SearchBox.Text = ""; SearchBar.Visibility = Visibility.Collapsed; LoadActiveTab(); }
    private void SearchBox_TextChanged(object s, TextChangedEventArgs e) => _ = RunSearchAsync(SearchBox.Text);
    private void SearchOpt_Changed(object s, RoutedEventArgs e) { if (!string.IsNullOrWhiteSpace(SearchBox.Text)) _ = RunSearchAsync(SearchBox.Text); }
    private void SearchBox_KeyDown(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == Key.Escape) { CloseSearch(); e.Handled = true; } }

    private async Task RunSearchAsync(string query)
    {
        _searchCts?.Cancel(); _searchCts?.Dispose(); _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        if (string.IsNullOrWhiteSpace(query)) { LoadActiveTab(); return; }
        try { await Task.Delay(100, ct); } catch { return; }
        var res = await _search.SearchAsync(_config, _config.ActiveTabIndex, query, AllTabsToggle.IsChecked == true, RegexToggle.IsChecked == true, ct);
        if (ct.IsCancellationRequested) return;
        _currentItems = res.Select(x => x.Item).ToList();
        var subs = res.GroupBy(x => x.Item.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Subtitle, StringComparer.OrdinalIgnoreCase);
        RenderItems(_currentItems, subs);
    }

    private void BackBtn_Click(object s, RoutedEventArgs e) => GoBack();
    private void ForwardBtn_Click(object s, RoutedEventArgs e) => GoForward();
    private void RootBtn_Click(object s, RoutedEventArgs e) => NavigateTo(null);

    private void Window_PreviewMouseDown(object s, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1) { GoBack(); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2) { GoForward(); e.Handled = true; }
    }

    private void PasteFromClipboard()
    {
        var tab = ActiveTab;
        if (tab is null || !System.Windows.Clipboard.ContainsFileDropList()) return;

        var files = System.Windows.Clipboard.GetFileDropList().Cast<string>().Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (files.Count == 0) return;

        var nav = GetNav(tab);
        if (WpfShellService.DropPathsIntoTab(tab, nav.CurrentPath, files, copy: true, createShortcut: false))
        {
            RefreshView();
            _save();
        }
    }

    private void ItemsArea_RightClick(object s, MouseButtonEventArgs e)
    {
        var menu = new WpfContextMenu();
        var paste = new WpfMenuItem
        {
            Header = "Paste (Ctrl+V)",
            IsEnabled = System.Windows.Clipboard.ContainsFileDropList()
        };
        paste.Click += (_, _) => PasteFromClipboard();
        menu.Items.Add(paste);
        if (s is FrameworkElement fe) { fe.ContextMenu = menu; menu.IsOpen = true; }
    }

    private void Window_PreviewKeyDown(object s, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !SearchBox.IsFocused)
        {
            if (e.Key == Key.V)
            {
                PasteFromClipboard();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.C && !string.IsNullOrWhiteSpace(_selectedPath))
            {
                var list = new System.Collections.Specialized.StringCollection { _selectedPath };
                System.Windows.Clipboard.SetFileDropList(list);
                e.Handled = true;
                return;
            }
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.SystemKey == Key.Left) { GoBack(); e.Handled = true; }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.SystemKey == Key.Right) { GoForward(); e.Handled = true; }
    }

    private void TabStripScroll_PreviewMouseWheel(object s, MouseWheelEventArgs e)
    {
        TabStripScroll.ScrollToHorizontalOffset(TabStripScroll.HorizontalOffset - e.Delta * 0.5);
        e.Handled = true;
    }

    private void ContentHost_PreviewMouseWheel(object s, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _config.Style.IconSize = Math.Clamp(_config.Style.IconSize + (e.Delta > 0 ? 4 : -4), 24, 96);
            ApplyStyle(); _save(); e.Handled = true;
            return;
        }

        // Shift + MouseWheel scrolls horizontally; normal wheel scrolls vertically
        var target = ItemsScroll.Visibility == Visibility.Visible ? ItemsScroll : FreeformScroll;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (target.ScrollableWidth > 0)
            {
                target.ScrollToHorizontalOffset(target.HorizontalOffset - e.Delta * 0.5);
                e.Handled = true;
            }
            return;
        }

        if (target.ScrollableHeight > 0)
        {
            target.ScrollToVerticalOffset(target.VerticalOffset - e.Delta * 0.5);
            e.Handled = true;
        }
        else if (target.ScrollableWidth > 0)
        {
            target.ScrollToHorizontalOffset(target.HorizontalOffset - e.Delta * 0.5);
            e.Handled = true;
        }
    }

    private static MediaColor ParseColor(string hex, double opacity)
    {
        hex = (hex ?? "").TrimStart('#');
        byte a = (byte)(Math.Clamp(opacity, 0, 1) * 255), r = 30, g = 30, b = 36;
        try
        {
            if (hex.Length == 6) { r = Convert.ToByte(hex[..2], 16); g = Convert.ToByte(hex[2..4], 16); b = Convert.ToByte(hex[4..6], 16); }
            else if (hex.Length == 8) { a = (byte)(Convert.ToByte(hex[..2], 16) * Math.Clamp(opacity, 0, 1)); r = Convert.ToByte(hex[2..4], 16); g = Convert.ToByte(hex[4..6], 16); b = Convert.ToByte(hex[6..8], 16); }
        }
        catch { }
        return MediaColor.FromArgb(a, r, g, b);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
}

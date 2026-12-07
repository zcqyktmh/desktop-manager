using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using DesktopManager.Models;

namespace DesktopManager;

internal sealed class DockAppPicker : Window
{
    internal sealed record ApplicationEntry(string Name, string Path, string Category = "其他应用", bool SystemApp = false, bool Folder = false, bool AutomaticFolder = false);
    private sealed class LaunchTile(ApplicationEntry entry) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name => entry.Name;
        public string Path => entry.Path;
        public bool Folder => entry.Folder;
        public bool AutomaticFolder => entry.AutomaticFolder;
        public string Category => entry.Category;
        public string Initial => Folder ? "▤" : Name.Length == 0 ? "?" : Name[..1];
        public ImageSource? Icon { get; private set; }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void SetIcon(ImageSource? icon)
        {
            if (icon is null) return;
            Icon = icon;
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
        }
    }

    private const int PageSize = 24;
    private readonly TranslateTransform _pageMotion = new();
    private readonly TranslateTransform _neighborMotion = new();
    private readonly ListBox _neighbor = new() { IsHitTestVisible = false, Focusable = false, Visibility = Visibility.Collapsed };
    private LaunchTile[] _neighborTiles = [];
    private LaunchTile[] _visibleTiles = [];
    private int _neighborDirection;
    private bool? _verticalSwipe;
    private bool _settling;
    private static Task<ApplicationEntry[]>? _catalog;
    private ApplicationEntry[] _entries = [];
    private readonly ListBox _apps = new();
    private readonly TextBox _search = new();
    private readonly AppState _state;
    private readonly Action? _save;
    private bool _folderDialog;
    private string? _folder;
    private Button? _backToApps;
    private bool _automaticFolder;
    private readonly TextBlock _pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 60, TextAlignment = TextAlignment.Center };
    private readonly Button _previous = new() { Content = "‹", Width = 34, Height = 29, ToolTip = "上一页" };
    private readonly Button _next = new() { Content = "›", Width = 34, Height = 29, ToolTip = "下一页" };
    private readonly bool _pin;
    private readonly Func<string, ImageSource?> _readIcon;
    private int _page, _generation;
    private bool _closed;
    private TouchDevice? _touch;
    private bool _mouseDrag;
    private bool _gestureMoved;
    private long _lastTouchAt = -10000;
    private Point _touchStart;
    private long _touchDownAt;
    private LaunchTile? _touchTile;
    public string? SelectedPath { get; private set; }
    public bool IsLaunchpad => !_pin;

    public DockAppPicker(bool pin, IEnumerable<ApplicationEntry> running, Func<string, ImageSource?> readIcon,
        System.Drawing.Rectangle monitor, int iconSize = 72, AppState? state = null, Action? save = null)
    {
        _pin = pin;
        _state = state ?? new AppState();
        _save = save;
        _readIcon = readIcon;
        Title = pin ? "选择要固定的应用" : "启动台";
        FontFamily = DockGlass.Typeface;
        Width = pin ? 630 : 710;
        Height = pin ? 510 : 565;
        MinWidth = 420;
        MinHeight = 330;
        ShowInTaskbar = false;
        WindowStartupLocation = pin ? WindowStartupLocation.CenterOwner : WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "AppBackground");
        SetResourceReference(ForegroundProperty, "PrimaryText");

        var runningSnapshot = running.ToArray();
        WarmCatalog();

        var layout = new DockPanel { Margin = new Thickness(22) };
        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, HorizontalAlignment = pin ? HorizontalAlignment.Left : HorizontalAlignment.Center };
        header.Children.Add(heading);
        var dismiss = new Button { Content = "×", Width = 34, Height = 29, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "关闭" };
        StyleLaunchButton(dismiss);
        AutomationProperties.SetName(dismiss, "关闭");
        dismiss.Click += (_, _) => Close();
        header.Children.Add(dismiss);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        _search.Margin = new Thickness(0, 0, 0, 12);
        _search.Padding = new Thickness(9, 7, 9, 7);
        AutomationProperties.SetName(_search, "搜索应用");
        _search.ToolTip = "输入应用名称搜索";
        _search.TextChanged += (_, _) => { _page = 0; Refresh(); };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down) return;
            _apps.Focus();
            e.Handled = true;
        };
        var searchContent = new Grid();
        searchContent.Children.Add(_search);
        var hint = new TextBlock
        {
            Text = "搜索应用", Foreground = DockGlass.Solid(0xBDFFFFFF), Margin = new Thickness(19, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        searchContent.Children.Add(hint);
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Border { Child = searchContent, CornerRadius = new CornerRadius(15), HorizontalAlignment = pin ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        if (!pin) searchBox.Width = 315;
        searchBox.Margin = new Thickness(0, 0, 0, 13);
        searchBox.Background = DockGlass.Solid(0x32FFFFFF);
        _search.Margin = new Thickness(10, 0, 10, 0);
        _search.Background = Brushes.Transparent;
        _search.Foreground = _search.CaretBrush = Brushes.White;
        _search.BorderThickness = new Thickness(0);
        DockPanel.SetDock(searchBox, Dock.Top);
        layout.Children.Add(searchBox);
        if (!pin) AddOrganizationControls(layout);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        if (pin)
        {
            var browse = new Button { Content = "浏览…", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
            StyleLaunchButton(browse);
            browse.Click += (_, _) =>
            {
                var file = new OpenFileDialog { Filter = "应用或快捷方式 (*.exe;*.lnk)|*.exe;*.lnk", CheckFileExists = true };
                if (file.ShowDialog(this) != true) return;
                SelectedPath = file.FileName;
                DialogResult = true;
            };
            controls.Children.Add(browse);
        }
        var confirm = new Button { Content = pin ? "固定到 Dock" : "打开应用", IsDefault = true, Padding = new Thickness(14, 6, 14, 6) };
        confirm.Click += (_, _) => Confirm();
        if (pin)
        {
            StyleLaunchButton(confirm);
            controls.Children.Add(confirm);
        }
        else
        {
            controls.HorizontalAlignment = HorizontalAlignment.Center;
            StyleLaunchButton(_previous);
            StyleLaunchButton(_next);
            controls.Children.Add(_previous);
            controls.Children.Add(_pageLabel);
            controls.Children.Add(_next);
            _previous.Click += (_, _) => TurnPage(-1);
            _next.Click += (_, _) => TurnPage(1);
            PreviewMouseWheel += (_, e) =>
            {
                if (e.Delta != 0) e.Handled = TurnPage(e.Delta < 0 ? 1 : -1);
            };
        }
        DockPanel.SetDock(controls, Dock.Bottom);
        layout.Children.Add(controls);
        if (pin) _apps.MouseDoubleClick += (_, _) => Confirm();

        if (!pin)
        {
            _apps.PreviewMouseLeftButtonDown += OnMouseDown;
            _apps.PreviewMouseMove += OnMouseMove;
            _apps.PreviewMouseLeftButtonUp += OnMouseUp;
            _apps.LostMouseCapture += (_, _) =>
            {
                if (!_mouseDrag) return;
                _mouseDrag = false;
                SnapPages(0);
            };
            _apps.PreviewTouchDown += OnTouchDown;
            _apps.PreviewTouchMove += OnTouchMove;
            _apps.PreviewTouchUp += OnTouchUp;
            _apps.LostTouchCapture += (_, e) =>
            {
                if (e.TouchDevice != _touch) return;
                _touch = null;
                SnapPages(0);
            };
        }
        _apps.SelectionChanged += (_, _) => confirm.IsEnabled = _apps.SelectedItem is not null;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        Foreground = Brushes.White;
        _apps.Background = DockGlass.Solid(0x17FFFFFF);
        _apps.Foreground = Brushes.White;
        _apps.BorderThickness = new Thickness(0);
        if (pin)
        {
            _apps.DisplayMemberPath = nameof(ApplicationEntry.Name);
        }
        else ConfigureLaunchGrid(Math.Clamp(iconSize, 48, 88));
        if (pin) layout.Children.Add(_apps);
        else
        {
            var viewport = new Grid { ClipToBounds = true };
            viewport.Children.Add(_apps);
            viewport.Children.Add(_neighbor);
            layout.Children.Add(viewport);
        }
        var surface = new Border
        {
            CornerRadius = new CornerRadius(32), Background = DockGlass.Panel,
            BorderBrush = DockGlass.Rim, BorderThickness = new Thickness(1)
        };
        if (pin)
        {
            surface.Child = layout;
            Content = surface;
        }
        else
        {
            var backdrop = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            backdrop.GradientStops.Add(new GradientStop(Color.FromArgb(242, 18, 35, 52), 0));
            backdrop.GradientStops.Add(new GradientStop(Color.FromArgb(231, 31, 41, 67), .56));
            backdrop.GradientStops.Add(new GradientStop(Color.FromArgb(243, 48, 34, 65), 1));
            var fullscreen = new Grid { Background = backdrop, ClipToBounds = true };
            var glow = new RadialGradientBrush
            {
                Center = new Point(.32, .16), GradientOrigin = new Point(.32, .16), RadiusX = .75, RadiusY = .84
            };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(97, 112, 174, 206), 0));
            glow.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            fullscreen.Children.Add(new Border { Background = glow, IsHitTestVisible = false });
            var wallpaperLayer = new Grid { IsHitTestVisible = false, ClipToBounds = true };
            fullscreen.Children.Insert(0, wallpaperLayer);
            Loaded += (_, _) => _ = LoadWallpaper(wallpaperLayer, backdrop);
            var gridBounds = new Border
            {
                Child = layout, MaxWidth = 1440, MaxHeight = 920, Margin = new Thickness(12),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
            };
            fullscreen.Children.Add(gridBounds);
            fullscreen.MouseLeftButtonUp += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, fullscreen)) Close();
            };
            Content = fullscreen;
            SourceInitialized += (_, _) => FillMonitor(monitor);
            Loaded += (_, _) => FillMonitor(monitor);
            Deactivated += (_, _) => Dispatcher.BeginInvoke(new Action(() => { if (!_closed && !_folderDialog && !IsActive) Close(); }));
            surface = gridBounds;
        }
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (!pin && e.Key == Key.Enter) { e.Handled = true; Confirm(); }
        };
        Closed += (_, _) => { _closed = true; _generation++; };
        Loaded += (_, _) =>
        {
            _search.Focus();
            surface.RenderTransformOrigin = new Point(.5, .5);
            var scale = new ScaleTransform(1, 1);
            surface.RenderTransform = scale;
            var timing = new CubicEase { EasingMode = EasingMode.EaseOut };
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(.3, 1, TimeSpan.FromMilliseconds(165)) { EasingFunction = timing });
            var zoom = new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = timing };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
            _ = LoadCatalog(runningSnapshot);
        };
    }

    private void BeginGesture(Point windowPoint, Point tilePoint)
    {
        _gestureMoved = false;
        _verticalSwipe = null;
        _touchStart = windowPoint;
        _touchDownAt = Environment.TickCount64;
        _touchTile = TileAt(tilePoint);
    }

    private bool IsPromotedTouch(MouseEventArgs e) =>
        e.StylusDevice is not null || _touch is not null || Environment.TickCount64 - _lastTouchAt < 400;

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsPromotedTouch(e) || _settling || !_apps.CaptureMouse()) return;
        _mouseDrag = true;
        BeginGesture(e.GetPosition(this), e.GetPosition(_apps));
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDrag || e.LeftButton != MouseButtonState.Pressed) return;
        MoveGesture(e.GetPosition(this));
        e.Handled = true;
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_mouseDrag || IsPromotedTouch(e)) return;
        _mouseDrag = false;
        _apps.ReleaseMouseCapture();
        EndGesture(e.GetPosition(this), e.GetPosition(_apps), false);
    }

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        _lastTouchAt = Environment.TickCount64;
        if (_settling || _mouseDrag || _touch is not null || !_apps.CaptureTouch(e.TouchDevice)) return;
        BeginGesture(e.GetTouchPoint(this).Position, e.GetTouchPoint(_apps).Position);
        _touch = e.TouchDevice;

    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        e.Handled = true;
        MoveGesture(e.GetTouchPoint(this).Position);
    }

    private void MoveGesture(Point point)
    {
        var travel = point - _touchStart;
        if (travel.Length > 14) _gestureMoved = true;
        if (_verticalSwipe is null)
        {
            if (travel.Length < 14) return;
            _verticalSwipe = Math.Abs(travel.Y) > Math.Abs(travel.X);
        }
        var vertical = _verticalSwipe.Value;
        var offset = vertical ? travel.Y : travel.X;
        var direction = offset < 0 ? 1 : -1;
        var extent = PageExtent(vertical);
        ShowNeighbor(direction);
        SetPageOffset(Math.Clamp(offset * (_neighborDirection == 0 ? .25 : 1), -extent, extent), vertical);
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (e.TouchDevice != _touch) return;
        _lastTouchAt = Environment.TickCount64;
        _touch = null;
        _apps.ReleaseTouchCapture(e.TouchDevice);
        EndGesture(e.GetTouchPoint(this).Position, e.GetTouchPoint(_apps).Position, true);
    }

    private void EndGesture(Point windowPoint, Point point, bool touch)
    {
        var travel = windowPoint - _touchStart;
        if (_verticalSwipe is bool vertical)
        {
            var offset = vertical ? travel.Y : travel.X;
            var direction = offset < 0 ? 1 : -1;
            SnapPages(Math.Abs(offset) >= 48 && _neighborDirection == direction ? direction : 0);
        }
        else if (!_gestureMoved && travel.Length <= 14 && _touchTile is not null && ReferenceEquals(_touchTile, TileAt(point)))
        {
            if (touch && Environment.TickCount64 - _touchDownAt >= 550 && !_touchTile.Folder)
            {
                ShowFolderMenu(_touchTile);
                return;
            }
            _apps.SelectedItem = _touchTile;
            Confirm();
        }
    }

    private bool TurnPage(int direction)
    {
        if (_settling || _touch is not null || !(direction > 0 ? _next : _previous).IsEnabled) return false;
        _verticalSwipe = false;
        ShowNeighbor(direction);
        SetPageOffset(0, false);
        SnapPages(direction);
        return true;
    }

    private double PageExtent(bool vertical) => Math.Max(1, vertical ? _apps.ActualHeight : _apps.ActualWidth);

    private void ShowNeighbor(int direction)
    {
        if (!(direction > 0 ? _next : _previous).IsEnabled) direction = 0;
        if (_neighborDirection == direction) return;
        _neighborDirection = direction;
        _neighbor.Visibility = direction == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (direction == 0) return;
        var tiles = CreateTiles(_page + direction);
        _neighborTiles = tiles;
        _neighbor.ItemsSource = tiles;
        _ = LoadIcons(tiles.Where(tile => !tile.Folder && tile.Icon is null).ToArray(), _generation);
    }

    private void SetPageOffset(double offset, bool vertical)
    {
        var neighborOffset = offset + _neighborDirection * PageExtent(vertical);
        _pageMotion.X = vertical ? 0 : offset;
        _pageMotion.Y = vertical ? offset : 0;
        _neighborMotion.X = vertical ? 0 : neighborOffset;
        _neighborMotion.Y = vertical ? neighborOffset : 0;
    }

    private void SnapPages(int direction)
    {
        if (_settling) return;
        var vertical = _verticalSwipe == true;
        var property = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        var end = -direction * PageExtent(vertical);
        var nextEnd = end + _neighborDirection * PageExtent(vertical);
        _settling = true;
        var generation = _generation;
        var animation = new DoubleAnimation((double)_pageMotion.GetValue(property), end, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += (_, _) =>
        {
            if (_closed) return;
            _pageMotion.BeginAnimation(property, null);
            _neighborMotion.BeginAnimation(property, null);
            if (direction != 0 && generation == _generation)
            {
                _page += direction;
                Refresh(_neighborTiles);
            }
            _neighborDirection = 0;
            _neighbor.Visibility = Visibility.Collapsed;
            _neighbor.ItemsSource = null;
            SetPageOffset(0, vertical);
            _settling = false;
        };
        _neighborMotion.BeginAnimation(property, new DoubleAnimation((double)_neighborMotion.GetValue(property), nextEnd, animation.Duration)
        {
            EasingFunction = animation.EasingFunction
        });
        _pageMotion.BeginAnimation(property, animation);
    }

    private LaunchTile? TileAt(Point point) =>
        _apps.InputHitTest(point) is DependencyObject element &&
        ItemsControl.ContainerFromElement(_apps, element) is ListBoxItem { Content: LaunchTile tile } ? tile : null;

    private void AddOrganizationControls(DockPanel layout)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
        var back = new Button { Content = "返回全部", Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(10, 3, 10, 3) };
        _backToApps = back;
        back.Visibility = Visibility.Collapsed;
        StyleLaunchButton(back);
        back.Click += (_, _) => { _folder = null; _page = 0; Refresh(); };
        bar.Children.Add(back);
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(bar);

        _apps.PreviewMouseRightButtonUp += (_, e) =>
        {
            var tile = TileAt(e.GetPosition(_apps));
            if (tile is null || tile.Folder) return;
            e.Handled = true;
            ShowFolderMenu(tile);
        };
    }

    private void ShowFolderMenu(LaunchTile tile)
    {
        var menu = new ContextMenu { PlacementTarget = _apps, Placement = PlacementMode.MousePoint };
        DockGlass.StyleMenu(menu);
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("新建文件夹并移入…", () =>
        {
            _folderDialog = true;
            try
            {
                var name = Microsoft.VisualBasic.Interaction.InputBox("为文件夹命名", "启动台").Trim();
                if (name.Length is > 0 and <= 40) MoveToFolder(tile.Path, name);
            }
            finally { _folderDialog = false; }
        });
        foreach (var name in _state.LaunchpadFolders.Values.Distinct(StringComparer.OrdinalIgnoreCase).Order())
            Add($"移入「{name}」", () => MoveToFolder(tile.Path, name));
        if (_state.LaunchpadFolders.ContainsKey(tile.Path))
            Add("移出文件夹", () => MoveToFolder(tile.Path, null));
        menu.IsOpen = true;
    }

    private void MoveToFolder(string path, string? folder)
    {
        if (folder is null) _state.LaunchpadFolders.Remove(path);
        else _state.LaunchpadFolders[path] = folder;
        _save?.Invoke();
        _page = 0;
        Refresh();
    }

    private ApplicationEntry[] FilterEntries(string query)
    {
        var entries = _entries.Where(app => app.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        if (_pin) return entries.ToArray();
        if (_state.LaunchpadHideSystemApps) entries = entries.Where(app => !app.SystemApp);
        if (_folder is not null)
            return entries.Where(app => _automaticFolder
                ? AutoCategory(app) == _folder && !_state.LaunchpadFolders.ContainsKey(app.Path)
                : _state.LaunchpadFolders.TryGetValue(app.Path, out var folder) &&
                    string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (query.Length > 0) return entries.ToArray();
        var apps = entries.ToArray();
        var manualNames = apps.Where(app => _state.LaunchpadFolders.ContainsKey(app.Path))
            .Select(app => _state.LaunchpadFolders[app.Path]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var manualFolders = manualNames.Order().Select(name => new ApplicationEntry(name, "", Folder: true));
        var unassigned = apps.Where(app => !_state.LaunchpadFolders.ContainsKey(app.Path));
        if (!_state.LaunchpadAutoOrganize) return manualFolders.Concat(unassigned).ToArray();

        var groups = unassigned.GroupBy(AutoCategory).ToArray();
        var automaticFolders = groups.Where(group => group.Key is not null && group.Count() > 1)
            .OrderBy(group => group.Key)
            .Select(group => new ApplicationEntry(manualNames.Contains(group.Key!) ? $"{group.Key} · 自动" : group.Key!,
                "", Category: group.Key!, Folder: true, AutomaticFolder: true));
        var looseApps = groups.Where(group => group.Key is null || group.Count() == 1).SelectMany(group => group);
        return manualFolders.Concat(automaticFolders).Concat(looseApps.OrderBy(app => app.Name)).ToArray();
    }

    private static readonly (string Category, string[] Keywords)[] AutomaticCategories =
    [
        ("浏览器", ["浏览器", "chrome", "firefox", "microsoft edge", "brave", "vivaldi", "opera browser"]),
        ("通讯与会议", ["微信", "we chat", "wechat", "钉钉", "飞书", "腾讯会议", "zoom", "microsoft teams", "slack", "discord", "telegram", "qq"]),
        ("办公与文档", ["office", "word", "excel", "powerpoint", "onenote", "outlook", "wps", "libreoffice", "acrobat", "pdf", "文档"]),
        ("开发工具", ["visual studio", "vscode", "cursor", "jetbrains", "pycharm", "intellij", "docker", "git", "postman", "开发"]),
        ("图像与设计", ["photoshop", "illustrator", "figma", "blender", "gimp", "krita", "设计", "绘图"]),
        ("影音播放", ["vlc", "potplayer", "spotify", "foobar", "网易云音乐", "音乐", "播放器", "视频"]),
        ("游戏与平台", ["steam", "epic games", "xbox", "battle.net", "游戏"]),
        ("网络与远程", ["vpn", "clash", "anydesk", "teamviewer", "todesk", "远程桌面", "向日葵"]),
        ("文件与压缩", ["7-zip", "winrar", "bandizip", "onedrive", "dropbox", "压缩", "网盘"])
    ];

    private static string? AutoCategory(ApplicationEntry app)
    {
        if (app.SystemApp) return "Windows 系统";
        var label = $"{app.Name} {app.Category}";
        foreach (var (category, keywords) in AutomaticCategories)
            if (keywords.Any(keyword => label.Contains(keyword, StringComparison.OrdinalIgnoreCase))) return category;
        return null;
    }

    private static bool IsWindowsPath(string path) =>
        path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private async Task LoadWallpaper(Grid layer, Brush tint)
    {
        var configured = _state.WallpaperPath;
        var bitmap = await Task.Run(() =>
        {
            try
            {
                var path = File.Exists(configured) ? configured : Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
                if (!File.Exists(path))
                    path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
                if (!File.Exists(path)) return null;
                using var file = File.OpenRead(path);
                var image = new BitmapImage();
                image.BeginInit();
                image.StreamSource = file;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 480;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Runtime.InteropServices.COMException)
            {
                return null;
            }
        });
        if (_closed || bitmap is null) return;
        layer.Children.Add(new Image
        {
            Source = bitmap, Stretch = Stretch.UniformToFill, Effect = new BlurEffect { Radius = 35, RenderingBias = RenderingBias.Performance },
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(1.07, 1.07)
        });
        layer.Children.Add(new Border { Background = tint, Opacity = .67 });
    }

    private void FillMonitor(System.Drawing.Rectangle bounds)
    {
        var window = new WindowInteropHelper(this).Handle;
        SetWindowPos(window, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x14);
    }

    internal static void WarmCatalog() => _catalog ??= Task.Run(() => KnownApplications().ToArray());

    private async Task LoadCatalog(ApplicationEntry[] running)
    {
        ApplicationEntry[] installed;
        try { installed = await _catalog!; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _catalog = null;
            installed = [];
        }
        if (_closed) return;
        _entries = installed.Concat(running.Select(app => IsWindowsPath(app.Path) ? app with { Category = "Windows 系统", SystemApp = true } : app)).DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        Refresh();
    }

    private void Refresh(LaunchTile[]? prepared = null)
    {
        if (_backToApps is not null)
            _backToApps.Visibility = _folder is null ? Visibility.Collapsed : Visibility.Visible;
        var query = _search.Text.Trim();
        var filtered = FilterEntries(query);
        if (_pin) _apps.ItemsSource = filtered;
        else
        {
            var pages = Math.Max(1, (filtered.Length + PageSize - 1) / PageSize);
            _page = Math.Clamp(_page, 0, pages - 1);
            _pageLabel.Text = filtered.Length == 0 ? "无结果" : $"{_page + 1} / {pages}";
            _previous.IsEnabled = _page > 0;
            _next.IsEnabled = _page + 1 < pages;
            var tiles = prepared ?? CreateTiles(_page, filtered);

            _apps.ItemsSource = tiles;
            _ = LoadIcons(tiles.Where(tile => !tile.Folder && tile.Icon is null).ToArray(), ++_generation);
        }
        _apps.SelectedIndex = _apps.Items.Count > 0 ? 0 : -1;
    }

    private LaunchTile[] CreateTiles(int page, ApplicationEntry[]? filtered = null)
    {
        var query = _search.Text.Trim();
        var entries = filtered ?? FilterEntries(query);
        var tiles = entries.Skip(page * PageSize).Take(PageSize).Select(app => new LaunchTile(app)).ToArray();
        foreach (var tile in tiles)
        {
            if (!tile.Folder)
            {
                tile.SetIcon(Services.DockIcons.Cached(tile.Path));
                continue;
            }
            var members = _entries.Where(app => (!_state.LaunchpadHideSystemApps || !app.SystemApp) &&
                (tile.AutomaticFolder
                    ? !_state.LaunchpadFolders.ContainsKey(app.Path) && AutoCategory(app) == tile.Category
                    : _state.LaunchpadFolders.TryGetValue(app.Path, out var folder) &&
                        string.Equals(folder, tile.Name, StringComparison.OrdinalIgnoreCase)));
            tile.SetIcon(DrawFolder(members.Take(4).ToArray()));
        }
        return tiles;
    }

    private static ImageSource DrawFolder(ApplicationEntry[] members)
    {
        var drawing = new DrawingGroup();
        using (var canvas = drawing.Open())
        {
            canvas.DrawRoundedRectangle(DockGlass.Gradient(0xD5E7F5FF, 0x847788BF), new Pen(DockGlass.Rim, 1),
                new Rect(2, 2, 68, 68), 17, 17);
            canvas.DrawRoundedRectangle(DockGlass.Solid(0x24213963), null, new Rect(9, 9, 54, 54), 12, 12);
            uint[] swatches = [0xFF679BE5, 0xFF8A83CD, 0xFF5EB3AA, 0xFFD396A8];
            for (var i = 0; i < members.Length; i++)
            {
                var bounds = new Rect(14 + i % 2 * 24, 14 + i / 2 * 24, 20, 20);
                canvas.DrawRoundedRectangle(DockGlass.Gradient(0xDFFFFFFF, swatches[i]), null, bounds, 5, 5);
                if (Services.DockIcons.Cached(members[i].Path) is ImageSource icon)
                {
                    bounds.Inflate(-2, -2);
                    canvas.DrawImage(icon, bounds);
                }
            }
        }
        drawing.Freeze();
        return new DrawingImage(drawing);
    }

    private async Task LoadIcons(LaunchTile[] tiles, int generation)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        await Task.WhenAll(Enumerable.Range(0, Math.Min(4, tiles.Length)).Select(LoadLane));

        async Task LoadLane(int lane)
        {
            for (var index = lane; index < tiles.Length; index += 4)
            {
                if (_closed || generation != _generation) return;
                var tile = tiles[index];
                var icon = await Task.Run(() => _readIcon(tile.Path));
                if (_closed || generation != _generation) return;
                tile.SetIcon(icon);
            }
        }
    }

    private void Confirm()
    {
        if (_apps.SelectedItem is LaunchTile { Folder: true } folder)
        {
            _automaticFolder = folder.AutomaticFolder;
            _folder = _automaticFolder ? folder.Category : folder.Name;
            _search.Text = "";
            _page = 0;
            Refresh();
            return;
        }
        SelectedPath = _apps.SelectedItem switch { ApplicationEntry app => app.Path, LaunchTile tile => tile.Path, _ => null };
        if (SelectedPath is null) return;
        if (_pin) DialogResult = true;
        else Close();
    }

    private void ConfigureLaunchGrid(int iconSize)
    {
        var grid = new FrameworkElementFactory(typeof(UniformGrid));
        grid.SetValue(UniformGrid.ColumnsProperty, 6);
        grid.SetValue(UniformGrid.RowsProperty, 4);
        _apps.ItemsPanel = new ItemsPanelTemplate(grid);
        _apps.Background = Brushes.Transparent;
        _apps.RenderTransform = _pageMotion;
        _apps.Foreground = Brushes.White;
        _apps.BorderThickness = new Thickness(0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_apps, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_apps, ScrollBarVisibility.Disabled);
        var tile = new FrameworkElementFactory(typeof(StackPanel));
        tile.SetValue(MarginProperty, new Thickness(0, 7, 0, 7));
        var basePlate = new FrameworkElementFactory(typeof(Border));
        basePlate.SetValue(WidthProperty, (double)iconSize);
        basePlate.SetValue(HeightProperty, (double)iconSize);
        basePlate.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
        var overlay = new FrameworkElementFactory(typeof(Grid));
        var initial = new FrameworkElementFactory(typeof(TextBlock));
        initial.SetBinding(TextBlock.TextProperty, new Binding(nameof(LaunchTile.Initial)));
        initial.SetValue(TextBlock.FontSizeProperty, 24.0);
        initial.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        initial.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var initialStyle = new Style(typeof(TextBlock));
        initialStyle.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
        var missing = new DataTrigger { Binding = new Binding(nameof(LaunchTile.Icon)), Value = null };
        missing.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
        initialStyle.Triggers.Add(missing);
        initial.SetValue(StyleProperty, initialStyle);
        overlay.AppendChild(initial);
        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetValue(MarginProperty, new Thickness(2));
        icon.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        icon.SetBinding(Image.SourceProperty, new Binding(nameof(LaunchTile.Icon)));
        overlay.AppendChild(icon);
        basePlate.AppendChild(overlay);
        tile.AppendChild(basePlate);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        label.SetValue(TextBlock.FontSizeProperty, 14.0);
        label.SetValue(TextBlock.ForegroundProperty, Brushes.White);
        label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        label.SetValue(MarginProperty, new Thickness(2, 6, 2, 0));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(LaunchTile.Name)));
        label.SetBinding(ToolTipProperty, new Binding(nameof(LaunchTile.Name)));
        tile.AppendChild(label);
        _apps.ItemTemplate = new DataTemplate { VisualTree = tile };
        _apps.ItemContainerStyle = LaunchTileStyle();
        _neighbor.ItemContainerStyle = _apps.ItemContainerStyle;
        _neighbor.ItemTemplate = _apps.ItemTemplate;
        _neighbor.ItemsPanel = _apps.ItemsPanel;
        _neighbor.Background = Brushes.Transparent;
        _neighbor.BorderThickness = new Thickness(0);
        _neighbor.Foreground = Brushes.White;
        _neighbor.RenderTransform = _neighborMotion;
        ScrollViewer.SetHorizontalScrollBarVisibility(_neighbor, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_neighbor, ScrollBarVisibility.Disabled);
    }

    private static void StyleLaunchButton(Button button)
    {
        button.Foreground = Brushes.White;
        button.Template = DockGlass.RoundedButton(13, DockGlass.Solid(0x30FFFFFF), DockGlass.Solid(0x59FFFFFF));
    }

    private static Style LaunchTileStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        var surface = new FrameworkElementFactory(typeof(Border)) { Name = "TileSurface" };
        surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        surface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        surface.SetValue(MarginProperty, new Thickness(3));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.Name = "LaunchIconContent";
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(RenderTransformOriginProperty, new Point(.5, .5));
        presenter.SetValue(RenderTransformProperty, new ScaleTransform(1, 1));
        surface.AppendChild(presenter);
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = surface };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)), "TileSurface"));
        template.Triggers.Add(hover);
        var focused = new Trigger { Property = IsKeyboardFocusWithinProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(60, 180, 214, 255)), "TileSurface"));
        template.Triggers.Add(focused);
        template.Triggers.Add(TileMotion(MouseEnterEvent, 1.075, 150));
        template.Triggers.Add(TileMotion(MouseLeaveEvent, 1, 180));
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private static EventTrigger TileMotion(RoutedEvent action, double size, int duration)
    {
        var storyboard = new Storyboard();
        var paths = new[]
        {
            new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleX)"),
            new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleY)")
        };
        foreach (var path in paths)
        {
            var animation = new DoubleAnimation(size, TimeSpan.FromMilliseconds(duration))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTargetName(animation, "LaunchIconContent");
            Storyboard.SetTargetProperty(animation, path);
            storyboard.Children.Add(animation);
        }
        var trigger = new EventTrigger(action);
        trigger.Actions.Add(new BeginStoryboard { Storyboard = storyboard });
        return trigger;
    }

    private static IEnumerable<ApplicationEntry> KnownApplications()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var directory = Environment.GetFolderPath(folder);
            if (!Directory.Exists(directory)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var path in Directory.EnumerateFiles(directory, "*.lnk", options))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith("卸载", StringComparison.Ordinal) || name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(directory, path);
                var category = relative.Contains(Path.DirectorySeparatorChar) ? relative.Split(Path.DirectorySeparatorChar)[0] : "其他应用";
                var system = category.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) ||
                    category is "系统工具" or "附件" or "辅助功能" or "管理工具";
                yield return new ApplicationEntry(name, path, system ? "Windows 系统" : category, system);
            }
        }
    }

    internal static string ApplicationIdentity(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return path;
            shell = Activator.CreateInstance(shellType);
            if (shell is null) return path;
            shortcut = ((dynamic)shell).CreateShortcut(path);
            string target = ((dynamic)shortcut!).TargetPath;
            return target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : path;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return path; }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}

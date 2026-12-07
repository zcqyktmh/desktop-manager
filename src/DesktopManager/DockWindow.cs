using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopManager.Models;
using DesktopManager.Services;
using Forms = System.Windows.Forms;

namespace DesktopManager;

internal sealed class DockWindow : Window
{
    private double Pitch => _size + 12;
    private double TileSize => _size + 11;
    private const int MaxVisibleApps = 14;
    private readonly AppState _state;
    private readonly Action _save;
    private readonly Action _disable;
    private readonly Canvas _surface = new();
    private readonly Border _plate = new();
    private readonly TranslateTransform _platePosition = new();
    private readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Tile> _tiles = [];
    private readonly Dictionary<string, string> _identities = new(StringComparer.OrdinalIgnoreCase);
    private List<DockWindows.AppWindow> _windows = [];
    private System.Drawing.Rectangle _screen;
    private TimeSpan _leaveDeadline;
    private TimeSpan _lastFrame;
    private TimeSpan _lastRefresh;
    private bool _targetVisible;
    private bool _menuOpen;
    private bool _refreshing;
    private bool _closed;
    private int _size;
    private Window? _panel;
    private Button? _hoverTile;
    private string? _previewPath;
    private TimeSpan _previewAt;
    private string? _clickedPath;
    private nint _lastApplicationForeground;
    private TimeSpan _closePreviewAt;
    private double _reveal;
    private Point? _dragOrigin;
    private string? _dragPath;

    private sealed record Tile(Button Button, ScaleTransform Scale, TranslateTransform Position)
    {
        public double ScaleVelocity;
        public double PositionVelocity;
    }

    public DockWindow(AppState state, Action save, Action openSettings, Action disable)
    {
        _state = state;
        _size = Math.Clamp(state.DockSize, 32, 72);
        _save = save;
        _disable = disable;
        Title = "Desktop Manager Dock";
        FontFamily = DockGlass.Typeface;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.Manual;
        Width = 520;
        Height = 121;
        Opacity = 0;
        Content = _surface;
        _plate.Height = 61;
        _plate.Background = DockGlass.Frost;
        _plate.BorderBrush = DockGlass.Rim;
        _plate.BorderThickness = new Thickness(1);
        _plate.IsHitTestVisible = false;
        _plate.RenderTransform = _platePosition;
        _surface.Children.Add(_plate);
        OpenSettings = openSettings;
        _edgeTimer.Tick += CheckEdge;
        _edgeTimer.Start();
        DockAppPicker.WarmCatalog();
        _ = RefreshWindows();
    }

    private Action OpenSettings { get; }

    private void CheckEdge(object? sender, EventArgs e)
    {
        var foreground = DockWindows.ForegroundWindow;
        if (foreground != 0 && !DockWindows.IsCurrentProcessWindow(foreground))
            _lastApplicationForeground = foreground;
        if (_panel is DockAppPicker { IsLaunchpad: true })
        {
            _targetVisible = false;
            return;
        }
        var cursor = Forms.Cursor.Position;
        var screen = Forms.Screen.FromPoint(cursor).Bounds;
        var onEdge = cursor.Y >= screen.Bottom - 2 && cursor.Y < screen.Bottom;
        var interacting = _menuOpen || _panel is not null;
        var requestedSize = Math.Clamp(_state.DockSize, 32, 72);
        if (requestedSize != _size && !interacting)
        {
            _size = requestedSize;
            if (IsVisible) Rebuild();
        }
        if ((onEdge || (_state.DockAlwaysVisible && !IsVisible)) && !interacting &&
            (!IsVisible || screen != _screen) && !DockWindows.CoversScreen(screen))
        {
            _screen = screen;
            Rebuild();
            Show();
            Place();
            CompositionTarget.Rendering -= Animate;
            CompositionTarget.Rendering += Animate;
            _lastFrame = _clock.Elapsed;
        }

        if (!IsVisible) return;
        var local = PointFromScreen(new Point(cursor.X, cursor.Y));
        CheckPreview(local, new Point(cursor.X, cursor.Y));
        var inside = local.X >= 0 && local.X < ActualWidth && local.Y >= 0 && local.Y <= ActualHeight + 3;
        if ((onEdge && screen == _screen) || inside || interacting)
            _leaveDeadline = _clock.Elapsed + TimeSpan.FromMilliseconds(310);
        _targetVisible = interacting || ((_state.DockAlwaysVisible || _clock.Elapsed < _leaveDeadline) && !DockWindows.CoversScreen(_screen));
        if (!_refreshing && _clock.Elapsed - _lastRefresh > TimeSpan.FromMilliseconds(450))
            _ = RefreshWindows();
    }

    private void CheckPreview(Point local, Point screen)
    {
        if (_menuOpen || _panel is DockAppPicker || !_targetVisible || _reveal < .85) return;
        var now = _clock.Elapsed;
        if (_panel is DockPreviewWindow preview && preview.IsVisible)
        {
            var point = preview.PointFromScreen(screen);
            if (new Rect(0, 0, preview.ActualWidth, preview.ActualHeight + 14).Contains(point))
            {
                _closePreviewAt = now + TimeSpan.FromMilliseconds(240);
                return;
            }
        }

        var tile = _tiles.Select(item => item.Button).FirstOrDefault(button =>
            button.Tag is ValueTuple<string, Border> &&
            button.TransformToVisual(_surface).TransformBounds(new Rect(0, 0, button.ActualWidth, button.ActualHeight)).Contains(local));
        if (_clickedPath is not null && tile?.Tag is ValueTuple<string, Border> clicked &&
            string.Equals(clicked.Item1, _clickedPath, StringComparison.OrdinalIgnoreCase)) return;
        _clickedPath = null;
        if (!ReferenceEquals(tile, _hoverTile))
        {
            _hoverTile = tile;
            _previewAt = now + TimeSpan.FromMilliseconds(280);
        }
        if (tile?.Tag is ValueTuple<string, Border> tag && string.Equals(tag.Item1, _previewPath, StringComparison.OrdinalIgnoreCase))
        {
            _closePreviewAt = now + TimeSpan.FromMilliseconds(240);
            return;
        }
        if (_panel is DockPreviewWindow old && now >= _closePreviewAt) old.Close();
        if (tile?.Tag is not ValueTuple<string, Border> next || now < _previewAt) return;
        _previewAt = TimeSpan.MaxValue;
        OpenPreview(next.Item1, tile);
    }

    private async Task RefreshWindows()
    {
        _refreshing = true;
        try
        {
            var result = await Task.Run(DockWindows.List);
            if (_closed || _menuOpen || _panel is not null || result.SequenceEqual(_windows)) return;
            var previous = AppPaths();
            _windows = result;
            if (IsVisible && !previous.SequenceEqual(AppPaths(), StringComparer.OrdinalIgnoreCase)) Rebuild();
            else UpdateRunningIndicators();
        }
        finally
        {
            _lastRefresh = _clock.Elapsed;
            _refreshing = false;
        }
    }

    private string[] AppPaths() => (_state.DockPinnedApps ?? [])
        .Concat(_windows.Select(window => window.Path).Order(StringComparer.OrdinalIgnoreCase))
        .DistinctBy(Identity, StringComparer.OrdinalIgnoreCase).ToArray();

    private string Identity(string path)
    {
        if (!_identities.TryGetValue(path, out var identity))
            _identities[path] = identity = DockAppPicker.ApplicationIdentity(path);
        return identity;
    }

    private void Rebuild()
    {
        var paths = AppPaths();
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var capacity = Math.Clamp((int)((_screen.Width / dpi - 76) / Pitch) - 2, 1, MaxVisibleApps);
        foreach (var tile in _tiles) _surface.Children.Remove(tile.Button);
        _tiles.Clear();
        AddTile(CreateLaunchGlyph(), "启动台", () => ShowApplications(false));
        foreach (var path in paths.Take(capacity)) AddAppTile(path);
        AddTile(CreateSettingsGlyph(), "Dock 设置与恢复", () => ShowMenu(_tiles[^1].Button, menu =>
        {
            AddMenuItem(menu, "选择要固定的应用…", () => Dispatcher.BeginInvoke(new Action(() => ShowApplications(true))));
            foreach (var path in paths.Skip(capacity))
                AddMenuItem(menu, Path.GetFileNameWithoutExtension(path), () => Dispatcher.BeginInvoke(new Action(() => UseApp(path))));
            AddMenuItem(menu, "打开设置", OpenSettings);
            AddMenuItem(menu, "关闭 Dock 并恢复任务栏", _disable);
        }));
        Width = _tiles.Count * Pitch + 76;
        Height = _size * 1.75 + 41;
        _plate.Height = TileSize + 10;
        _plate.CornerRadius = new CornerRadius(_plate.Height * .40);
        _plate.Width = _tiles.Count * Pitch + 20;
        Canvas.SetLeft(_plate, 28);
        Canvas.SetTop(_plate, Height - _plate.Height - 4);
        UpdateRunningIndicators();
        if (IsVisible) Place();
    }

    private void AddAppTile(string path)
    {
        var title = Path.GetFileNameWithoutExtension(path);
        var label = new TextBlock
        {
            Text = title[..Math.Min(2, title.Length)], HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var icon = new Image { Width = _size * .73, Height = _size * .73 };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        var iconContent = new Grid();
        iconContent.Children.Add(label);
        iconContent.Children.Add(icon);
        var button = AddTile(iconContent, title, () => UseApp(path));
        var identity = Identity(path);
        _ = LoadIcon(path, identity, icon, label);
        var dot = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = DockGlass.Ink, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
        var content = new Grid();
        content.Children.Add(new ContentPresenter { Content = button.Content, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(dot);
        button.Content = content;
        button.Tag = (path, dot);
        button.AllowDrop = true;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragPath = IsPinned(path) ? path : null;
            _dragOrigin = e.GetPosition(_surface);
        };
        button.PreviewMouseLeftButtonUp += (_, _) => ClearDrag();
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _dragOrigin is not Point origin || _dragPath != path) return;
            var delta = e.GetPosition(_surface) - origin;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            ClearDrag();
            _menuOpen = true;
            try { DragDrop.DoDragDrop(button, new DataObject("DesktopManager.DockPin", path), DragDropEffects.Move); }
            finally { _menuOpen = false; }
            e.Handled = true;
        };
        button.DragOver += (_, e) =>
        {
            e.Effects = IsPinned(path) && e.Data.GetDataPresent("DesktopManager.DockPin")
                ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            if (e.Data.GetData("DesktopManager.DockPin") is not string source || source == path ||
                !IsPinned(source) || !IsPinned(path)) return;
            var target = _state.DockPinnedApps.FindIndex(value => string.Equals(value, path, StringComparison.OrdinalIgnoreCase));
            _state.DockPinnedApps.RemoveAll(value => string.Equals(value, source, StringComparison.OrdinalIgnoreCase));
            _state.DockPinnedApps.Insert(target, source);
            _save();
            Dispatcher.BeginInvoke(new Action(() => { if (!_closed) Rebuild(); }));
            e.Handled = true;
        };
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(button, menu =>
            {
                if (IsPinned(path))
                    AddMenuItem(menu, "取消固定", () => ChangePin(path, false));
                else
                    AddMenuItem(menu, "固定到 Dock", () => ChangePin(path, true));
                AddMenuItem(menu, "打开新窗口", () => Launch(path));
                if (_windows.Any(window => string.Equals(window.Path, identity, StringComparison.OrdinalIgnoreCase)))
                {
                    AddMenuItem(menu, "退出应用", () => QuitApplication(identity, title, false));
                    if (!string.Equals(identity, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), StringComparison.OrdinalIgnoreCase))
                        AddMenuItem(menu, "强制退出应用…", () => QuitApplication(identity, title, true));
                }
            });
        };
    }

    private static async Task LoadIcon(string path, string identity, Image icon, TextBlock label)
    {
        var bitmap = await Task.Run(() => DockIcons.Load(path) ?? DockIcons.Load(identity));
        if (bitmap is null) return;
        icon.Source = bitmap;
        label.Visibility = Visibility.Collapsed;
    }

    private FrameworkElement CreateLaunchGlyph()
    {
        var grid = new UniformGrid { Rows = 3, Columns = 3, Width = _size * .73, Height = _size * .73 };
        uint[] colors = [0xFF638CF7, 0xFF68BCD8, 0xFF71B99C, 0xFF807EE1, 0xFF6A9CCE, 0xFFE0AA63, 0xFFA57EC9, 0xFFDB839D, 0xFF6484BD];
        foreach (var color in colors)
            grid.Children.Add(new Border
            {
                Margin = new Thickness(_size * .026), CornerRadius = new CornerRadius(_size * .054),
                Background = DockGlass.Gradient(0xACFFFFFF, color)
            });
        return grid;
    }

    private FrameworkElement CreateSettingsGlyph()
    {
        var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var drawing = geometry.Open())
        {
            const int points = 32;
            for (var i = 0; i < points; i++)
            {
                var angle = -Math.PI / 2 + i * Math.Tau / points;
                var radius = i % 4 is 0 or 3 ? 12.1 : 16;
                var point = new Point(16 + Math.Cos(angle) * radius, 16 + Math.Sin(angle) * radius);
                if (i == 0) drawing.BeginFigure(point, true, true);
                else drawing.LineTo(point, true, false);
            }
        }
        geometry.Freeze();
        var gear = new CombinedGeometry(GeometryCombineMode.Exclude, geometry,
            new EllipseGeometry(new Point(16, 16), 5.2, 5.2));
        return new System.Windows.Shapes.Path
        {
            Data = gear, Width = _size * .73, Height = _size * .73, Stretch = Stretch.Uniform,
            Fill = DockGlass.Gradient(0xFF899DB5, 0xFF394F72)
        };
    }

    private bool IsPinned(string path) => _state.DockPinnedApps.Contains(path, StringComparer.OrdinalIgnoreCase);

    private void ClearDrag()
    {
        _dragPath = null;
        _dragOrigin = null;
    }

    private Button AddTile(object content, string title, Action click)
    {
        if (content is string label)
            content = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content = new Border
        {
            Child = content as UIElement,
            Width = _size, Height = _size, CornerRadius = new CornerRadius(_size * .24),
            Background = DockGlass.Gradient(0xF1FFFFFF, 0xC5CBDBF2),
            BorderBrush = DockGlass.Rim, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0)
        };
        var scale = new ScaleTransform(1, 1);
        var position = new TranslateTransform();
        var transform = new TransformGroup();
        transform.Children.Add(scale);
        transform.Children.Add(position);
        var hitArea = new FrameworkElementFactory(typeof(Border));
        hitArea.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Stretch);
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        hitArea.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = hitArea };
        var button = new Button
        {
            Content = content, Width = TileSize, Height = TileSize, FontSize = _size * .49, Foreground = DockGlass.Ink, Template = template,
            ToolTip = title, Cursor = Cursors.Hand, RenderTransform = transform, RenderTransformOrigin = new Point(.5, .82)
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => click();
        Canvas.SetLeft(button, 38 + Pitch * _tiles.Count);
        Canvas.SetTop(button, Height - TileSize - 9);
        _surface.Children.Add(button);
        _tiles.Add(new Tile(button, scale, position));
        return button;
    }

    private void QuitApplication(string identity, string title, bool force)
    {
        if (force && MessageBox.Show($"确定强制退出「{title}」？未保存的内容可能会丢失。",
                "强制退出应用", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;
        var matches = DockWindows.List().Where(window =>
            string.Equals(window.Path, identity, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (!force)
        {
            foreach (var window in matches) DockWindows.RequestClose(window.Handle);
            return;
        }
        var failed = false;
        foreach (var window in matches)
            if (DockWindows.IsWindow(window.Handle) && !DockWindows.ForceQuit(window.Handle, identity)) failed = true;
        if (failed)
            MessageBox.Show($"无法强制退出「{title}」的部分进程。", "强制退出应用", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void UseApp(string path)
    {
        var foreground = DockWindows.ForegroundWindow;
        if (DockWindows.IsCurrentProcessWindow(foreground)) foreground = _lastApplicationForeground;
        _clickedPath = path;
        if (_panel is DockPreviewWindow preview) preview.Close();
        var identity = Identity(path);
        var target = DockWindows.List().FirstOrDefault(window =>
            string.Equals(window.Path, identity, StringComparison.OrdinalIgnoreCase));
        if (target is null) Launch(path);
        else
        {
            if (foreground != target.Handle) DockWindows.Activate(target.Handle);
            else if (_state.DockRepeatClickAction == "Minimize")
            {
                _lastApplicationForeground = 0;
                DockWindows.Minimize(target.Handle);
            }
            else if (_state.DockRepeatClickAction == "Maximize") DockWindows.ToggleMaximized(target.Handle);
            else DockWindows.Activate(target.Handle);
        }
    }

    private void OpenPreview(string path, Button anchor)
    {
        var matches = _windows.Where(window => string.Equals(window.Path, Identity(path), StringComparison.OrdinalIgnoreCase) &&
            DockWindows.IsWindow(window.Handle)).ToArray();
        if (matches.Length == 0) return;
        if (string.Equals(path, _previewPath, StringComparison.OrdinalIgnoreCase) && _panel is DockPreviewWindow) return;
        _panel?.Close();
        var point = anchor.PointToScreen(new Point(anchor.ActualWidth / 2, 0));
        var preview = new DockPreviewWindow(this, point, matches, false);
        _panel = preview;
        _previewPath = path;
        _closePreviewAt = _clock.Elapsed + TimeSpan.FromMilliseconds(300);
        preview.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_panel, preview)) return;
            _panel = null;
            _previewPath = null;
        };
        preview.Show();
    }

    private static void Launch(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "Desktop Manager Dock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowApplications(bool pin)
    {
        _panel?.Close();
        var entries = _windows.Select(window => new DockAppPicker.ApplicationEntry(Path.GetFileNameWithoutExtension(window.Path), window.Path));
        var picker = new DockAppPicker(pin, entries, DockIcons.Load, _screen, _state.LaunchpadIconSize, _state, _save);
        _panel = picker;
        if (!pin)
        {
            picker.Closed += (_, _) =>
            {
                if (ReferenceEquals(_panel, picker)) _panel = null;
                if (!_closed && picker.SelectedPath is string path)
                    Dispatcher.BeginInvoke(new Action(() => Launch(path)));
            };
            picker.Show();
            picker.Activate();
            return;
        }
        picker.Owner = this;
        try
        {
            if (picker.ShowDialog() != true || picker.SelectedPath is not string path) return;
            ChangePin(path, true);
        }
        finally { if (ReferenceEquals(_panel, picker)) _panel = null; }
    }

    private void ChangePin(string path, bool pin)
    {
        _state.DockPinnedApps.RemoveAll(value => string.Equals(value, path, StringComparison.OrdinalIgnoreCase));
        if (pin) _state.DockPinnedApps.Add(path);
        _save();
        Rebuild();
    }

    private void ShowMenu(Button anchor, Action<ContextMenu> fill)
    {
        if (_menuOpen) return;
        if (_panel is DockPreviewWindow preview) preview.Close();
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        DockGlass.StyleMenu(menu);
        fill(menu);
        _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        menu.IsOpen = true;
    }

    private static void AddMenuItem(ContextMenu menu, string title, Action execute)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => execute();
        menu.Items.Add(item);
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Round(Width * dpi.DpiScaleX);
        var height = (int)Math.Round(Height * dpi.DpiScaleY);
        SetWindowPos(hwnd, new nint(-1), _screen.Left + (_screen.Width - width) / 2, _screen.Bottom - height, width, height, 0x10);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Rebuild(); }));
    }

    private void Animate(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        var dt = Math.Clamp((now - _lastFrame).TotalSeconds, 0, .05);
        _lastFrame = now;
        _reveal += ((_targetVisible ? 1 : 0) - _reveal) * (1 - Math.Exp(-dt * 23));
        if (!_targetVisible && _reveal < .012)
        {
            CompositionTarget.Rendering -= Animate;
            Hide();
            _reveal = 0;
            return;
        }

        Opacity = _reveal;
        var cursor = Mouse.GetPosition(_surface);
        var hover = _targetVisible && !_menuOpen && cursor.X >= 24 && cursor.X <= Width - 24 && cursor.Y >= 28 && cursor.Y <= Height;
        var slide = (1 - _reveal) * 28;
        _platePosition.Y = slide;
        const double response = 25;
        var damping = Math.Exp(-response * dt);
        for (var i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            var distance = (38 + Pitch * i + TileSize / 2 - cursor.X) / Pitch;
            var influence = hover ? Math.Exp(-distance * distance / 1.55) : 0;
            var pressed = tile.Button.IsPressed ? .10 : 0;
            var scale = Follow(tile.Scale.ScaleX, 1 + .52 * influence - pressed, ref tile.ScaleVelocity, dt, response, damping);
            tile.Scale.ScaleX = tile.Scale.ScaleY = scale;
            var spread = hover ? Pitch * .39 * Math.Tanh(distance * 1.05) : 0;
            tile.Position.X = Follow(tile.Position.X, spread, ref tile.PositionVelocity, dt, response, damping);
            tile.Position.Y = slide;
        }
    }

    private static double Follow(double current, double target, ref double velocity, double dt, double response, double damping)
    {
        // Critically damped spring. Preserve velocity as the pointer crosses from one tile to the next.
        var displacement = current - target;
        var slope = velocity + response * displacement;
        velocity = (velocity - response * slope * dt) * damping;
        return target + (displacement + slope * dt) * damping;
    }

    private void UpdateRunningIndicators()
    {
        var running = _windows.Select(window => window.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in _tiles)
            if (tile.Button.Tag is ValueTuple<string, Border> tag)
                tag.Item2.Opacity = running.Contains(Identity(tag.Item1)) ? 1 : 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _panel?.Close();
        _edgeTimer.Stop();
        CompositionTarget.Rendering -= Animate;
        base.OnClosed(e);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}

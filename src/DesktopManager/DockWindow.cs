using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopManager.Models;
using DesktopManager.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DesktopManager;

internal sealed class DockWindow : Window
{
    private const double Pitch = 55;
    private const double IconSize = 38;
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
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private List<DockWindows.AppWindow> _windows = [];
    private System.Drawing.Rectangle _screen;
    private TimeSpan _leaveDeadline;
    private TimeSpan _lastFrame;
    private TimeSpan _lastRefresh;
    private bool _targetVisible;
    private bool _menuOpen;
    private bool _refreshing;
    private bool _closed;
    private double _reveal;
    private Point? _dragOrigin;
    private string? _dragPath;

    private sealed record Tile(Button Button, ScaleTransform Scale, TranslateTransform Position);

    public DockWindow(AppState state, Action save, Action openSettings, Action disable)
    {
        _state = state;
        _save = save;
        _disable = disable;
        Title = "Desktop Manager Dock";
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
        _plate.CornerRadius = new CornerRadius(21);
        _plate.Background = new SolidColorBrush(Color.FromArgb(235, 31, 39, 52));
        _plate.BorderBrush = new SolidColorBrush(Color.FromArgb(155, 180, 204, 233));
        _plate.BorderThickness = new Thickness(1);
        _plate.IsHitTestVisible = false;
        _plate.RenderTransform = _platePosition;
        _surface.Children.Add(_plate);
        OpenSettings = openSettings;
        _edgeTimer.Tick += CheckEdge;
        _edgeTimer.Start();
        _ = RefreshWindows();
    }

    private Action OpenSettings { get; }

    private void CheckEdge(object? sender, EventArgs e)
    {
        var cursor = Forms.Cursor.Position;
        var screen = Forms.Screen.FromPoint(cursor).Bounds;
        var onEdge = cursor.Y >= screen.Bottom - 2 && cursor.Y < screen.Bottom;
        if (onEdge && !_menuOpen && (!IsVisible || screen != _screen) && !DockWindows.CoversScreen(screen))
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
        var inside = local.X >= 0 && local.X < ActualWidth && local.Y >= 0 && local.Y <= ActualHeight + 3;
        if ((onEdge && screen == _screen) || inside || _menuOpen)
            _leaveDeadline = _clock.Elapsed + TimeSpan.FromMilliseconds(310);
        _targetVisible = _clock.Elapsed < _leaveDeadline && (_menuOpen || !DockWindows.CoversScreen(_screen));
        if (!_refreshing && _clock.Elapsed - _lastRefresh > TimeSpan.FromMilliseconds(450))
            _ = RefreshWindows();
    }

    private async Task RefreshWindows()
    {
        _refreshing = true;
        try
        {
            var result = await Task.Run(DockWindows.List);
            if (_closed || _menuOpen || result.SequenceEqual(_windows)) return;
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
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private void Rebuild()
    {
        var paths = AppPaths();
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var capacity = Math.Clamp((int)((_screen.Width / dpi - 160) / Pitch), 1, MaxVisibleApps);
        foreach (var tile in _tiles) _surface.Children.Remove(tile.Button);
        _tiles.Clear();
        foreach (var path in paths.Take(capacity)) AddAppTile(path);
        AddTile("⚙", "Dock 设置与恢复", () => ShowMenu(_tiles[^1].Button, menu =>
        {
            AddMenuItem(menu, "固定应用…", PickApp);
            foreach (var path in paths.Skip(capacity))
                AddMenuItem(menu, Path.GetFileNameWithoutExtension(path), () => Dispatcher.BeginInvoke(new Action(() => UseApp(path))));
            AddMenuItem(menu, "打开设置", OpenSettings);
            AddMenuItem(menu, "关闭 Dock 并恢复任务栏", _disable);
        }));
        Width = _tiles.Count * Pitch + 76;
        _plate.Width = _tiles.Count * Pitch + 20;
        Canvas.SetLeft(_plate, 28);
        Canvas.SetTop(_plate, 56);
        UpdateRunningIndicators();
        if (IsVisible) Place();
    }

    private void AddAppTile(string path)
    {
        var title = Path.GetFileNameWithoutExtension(path);
        var icon = IconFor(path);
        var button = AddTile(icon is null ? title[..Math.Min(2, title.Length)] : new Image { Source = icon, Width = IconSize, Height = IconSize }, title, () => UseApp(path));
        var dot = new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3), Background = Brushes.LightSkyBlue, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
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
            });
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
            Content = content, Width = 54, Height = 54, FontSize = 21, Foreground = Brushes.White, Template = template,
            ToolTip = title, Cursor = Cursors.Hand, RenderTransform = transform, RenderTransformOrigin = new Point(.5, .82)
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => click();
        Canvas.SetLeft(button, 38 + Pitch * _tiles.Count);
        Canvas.SetTop(button, 59);
        _surface.Children.Add(button);
        _tiles.Add(new Tile(button, scale, position));
        return button;
    }

    private void UseApp(string path)
    {
        var matches = _windows.Where(window => string.Equals(window.Path, path, StringComparison.OrdinalIgnoreCase) &&
            DockWindows.IsWindow(window.Handle)).ToArray();
        if (matches.Length == 0) { Launch(path); return; }
        if (matches.Length == 1) { DockWindows.Activate(matches[0].Handle); return; }
        var anchor = _tiles.FirstOrDefault(tile => tile.Button.Tag is ValueTuple<string, Border> tag && tag.Item1 == path)?.Button ?? _tiles[^1].Button;
        ShowMenu(anchor, menu =>
        {
            foreach (var window in matches)
                AddMenuItem(menu, window.Title, () => DockWindows.Activate(window.Handle));
        });
    }

    private static void Launch(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "Desktop Manager Dock", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PickApp()
    {
        var picker = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true };
        if (picker.ShowDialog(this) == true) ChangePin(picker.FileName, true);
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
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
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

    private ImageSource? IconFor(string path)
    {
        if (_icons.TryGetValue(path, out var cached)) return cached;
        if (_icons.Count >= 128) _icons.Clear();
        ImageSource? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is not null)
            {
                image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or System.ComponentModel.Win32Exception) { }
        return _icons[path] = image;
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
        var blend = 1 - Math.Exp(-dt * 20);
        _reveal += ((_targetVisible ? 1 : 0) - _reveal) * blend;
        if (!_targetVisible && _reveal < .012)
        {
            CompositionTarget.Rendering -= Animate;
            Hide();
            _reveal = 0;
            return;
        }

        Opacity = _reveal;
        var cursor = Mouse.GetPosition(_surface);
        var hover = !_menuOpen && cursor.X >= 24 && cursor.X <= Width - 24 && cursor.Y >= 28 && cursor.Y <= Height;
        var slide = (1 - _reveal) * 28;
        _platePosition.Y = slide;
        for (var i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            var distance = (38 + Pitch * i + 27 - cursor.X) / Pitch;
            var influence = hover ? Math.Exp(-distance * distance / 1.55) : 0;
            var scale = tile.Scale.ScaleX + (1 + .48 * influence - tile.Scale.ScaleX) * blend;
            tile.Scale.ScaleX = tile.Scale.ScaleY = scale;
            tile.Position.X += (Math.Clamp(distance, -2, 2) * 16 * influence - tile.Position.X) * blend;
            tile.Position.Y = slide;
        }
    }

    private void UpdateRunningIndicators()
    {
        var running = _windows.Select(window => window.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in _tiles)
            if (tile.Button.Tag is ValueTuple<string, Border> tag)
                tag.Item2.Opacity = running.Contains(tag.Item1) ? 1 : 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _edgeTimer.Stop();
        CompositionTarget.Rendering -= Animate;
        base.OnClosed(e);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}

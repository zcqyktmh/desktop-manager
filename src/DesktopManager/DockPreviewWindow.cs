using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DesktopManager.Services;

namespace DesktopManager;

internal sealed class DockPreviewWindow : Window
{
    private readonly List<nint> _thumbnails = [];
    private readonly Stopwatch _entrance = new();
    private int _left, _top, _travel;

    public DockPreviewWindow(Window owner, Point anchor, IReadOnlyList<DockWindows.AppWindow> windows, bool activate)
    {
        Owner = owner;
        Title = "窗口预览";
        FontFamily = DockGlass.Typeface;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = activate;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = DockGlass.Preview;
        var cards = new List<(DockWindows.AppWindow Window, Border Surface)>();
        var row = new UniformGrid { Columns = Math.Min(4, windows.Count), Margin = new Thickness(8) };
        foreach (var window in windows)
        {
            var surface = new Border { Width = 164, Height = 94, CornerRadius = new CornerRadius(10), Background = DockGlass.Solid(0x320A1223) };
            var label = new TextBlock
            {
                Text = window.Title, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
                Width = 164, Margin = new Thickness(0, 6, 0, 0)
            };
            var stack = new StackPanel();
            stack.Children.Add(surface);
            stack.Children.Add(label);
            var button = new Button
            {
                Content = stack, Margin = new Thickness(4), Padding = new Thickness(7), ToolTip = window.Title,
                Template = DockGlass.RoundedButton(15, DockGlass.Solid(0x23FFFFFF), DockGlass.Solid(0x49FFFFFF))
            };
            button.Click += (_, _) =>
            {
                Deactivated -= ClosePreview;
                DockWindows.Activate(window.Handle);
                Close();
            };
            row.Children.Add(button);
            cards.Add((window, surface));
        }
        Content = new ScrollViewer { Content = row, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += (_, _) =>
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)anchor.X, (int)anchor.Y)).Bounds;
            _left = Math.Clamp((int)anchor.X - width / 2, screen.Left, Math.Max(screen.Left, screen.Right - width));
            _top = Math.Max(screen.Top, (int)anchor.Y - height - (int)(11 * dpi.DpiScaleY));
            _travel = (int)(12 * dpi.DpiScaleY);
            var cornerPreference = 2;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref cornerPreference, sizeof(int));
            Place(_top + _travel);
            _entrance.Start();
            CompositionTarget.Rendering += AnimateEntrance;
        };
        ContentRendered += (_, _) => UpdateThumbnails(cards);
        ((ScrollViewer)Content).ScrollChanged += (_, _) => { if (IsLoaded) UpdateThumbnails(cards); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Deactivated += ClosePreview;
    }

    private void ClosePreview(object? sender, EventArgs e) => Close();

    private void AnimateEntrance(object? sender, EventArgs e)
    {
        var progress = Math.Min(1, _entrance.Elapsed.TotalMilliseconds / 140);
        Place(_top + (int)Math.Round(_travel * Math.Pow(1 - progress, 3)));
        if (progress == 1) CompositionTarget.Rendering -= AnimateEntrance;
    }

    private void Place(int top) =>
        SetWindowPos(new WindowInteropHelper(this).Handle, new nint(-1), _left, top, 0, 0, 0x11);

    private void UpdateThumbnails(List<(DockWindows.AppWindow Window, Border Surface)> cards)
    {
        ClearThumbnails();
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var scroller = (ScrollViewer)Content;
        foreach (var (window, surface) in cards)
        {
            var point = surface.TranslatePoint(new Point(), this);
            if (point.Y < 0 || point.Y + surface.ActualHeight > scroller.ViewportHeight ||
                DwmRegisterThumbnail(hwnd, window.Handle, out var thumbnail) != 0) continue;
            var drawWidth = surface.ActualWidth;
            var drawHeight = surface.ActualHeight;
            if (DwmQueryThumbnailSourceSize(thumbnail, out var size) == 0 && size.Width > 0 && size.Height > 0)
            {
                var ratio = Math.Min(drawWidth / size.Width, drawHeight / size.Height);
                drawWidth = size.Width * ratio;
                drawHeight = size.Height * ratio;
            }
            var x = point.X + (surface.ActualWidth - drawWidth) / 2;
            var y = point.Y + (surface.ActualHeight - drawHeight) / 2;
            var properties = new ThumbnailProperties
            {
                Flags = 1 | 4 | 8,
                Destination = new NativeRect
                {
                    Left = (int)(x * dpi.DpiScaleX), Top = (int)(y * dpi.DpiScaleY),
                    Right = (int)((x + drawWidth) * dpi.DpiScaleX), Bottom = (int)((y + drawHeight) * dpi.DpiScaleY)
                },
                Opacity = 255,
                Visible = true
            };
            if (DwmUpdateThumbnailProperties(thumbnail, ref properties) == 0)
                _thumbnails.Add(thumbnail);
            else
                DwmUnregisterThumbnail(thumbnail);
        }
    }

    private void ClearThumbnails()
    {
        foreach (var thumbnail in _thumbnails) DwmUnregisterThumbnail(thumbnail);
        _thumbnails.Clear();
    }

    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= AnimateEntrance;
        ClearThumbnails();
        base.OnClosed(e);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeRect Destination, Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out NativeSize size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}

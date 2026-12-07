using System.Runtime.InteropServices;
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

    public DockPreviewWindow(Window owner, IReadOnlyList<DockWindows.AppWindow> windows)
    {
        Owner = owner;
        Title = "窗口预览";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = new SolidColorBrush(Color.FromRgb(34, 42, 55));
        var cards = new List<(DockWindows.AppWindow Window, Border Surface)>();
        var row = new UniformGrid { Columns = Math.Min(4, windows.Count), Margin = new Thickness(8) };
        foreach (var window in windows)
        {
            var surface = new Border { Width = 164, Height = 94, Background = new SolidColorBrush(Color.FromRgb(57, 71, 90)) };
            var label = new TextBlock
            {
                Text = window.Title, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
                Width = 164, Margin = new Thickness(0, 6, 0, 0)
            };
            var stack = new StackPanel();
            stack.Children.Add(surface);
            stack.Children.Add(label);
            var button = new Button { Content = stack, Margin = new Thickness(4), Padding = new Thickness(5), Background = Background, ToolTip = window.Title };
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
            var origin = owner.PointToScreen(new Point(owner.ActualWidth / 2, 0));
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)origin.X, (int)origin.Y)).Bounds;
            var left = Math.Clamp((int)origin.X - width / 2, screen.Left, Math.Max(screen.Left, screen.Right - width));
            var top = Math.Max(screen.Top, (int)origin.Y - height + (int)(30 * dpi.DpiScaleY));
            SetWindowPos(new WindowInteropHelper(this).Handle, new nint(-1), left, top, 0, 0, 0x11);
        };
        ContentRendered += (_, _) => UpdateThumbnails(cards);
        ((ScrollViewer)Content).ScrollChanged += (_, _) => { if (IsLoaded) UpdateThumbnails(cards); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Deactivated += ClosePreview;
    }

    private void ClosePreview(object? sender, EventArgs e) => Close();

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
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}

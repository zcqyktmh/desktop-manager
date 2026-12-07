using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopManager.Services;

internal static class DockIcons
{
    private static readonly ConcurrentDictionary<string, Lazy<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Load(string path) =>
        Cache.GetOrAdd(path, static key => new Lazy<ImageSource?>(() => Read(key))).Value;

    public static ImageSource? Cached(string path) =>
        Cache.TryGetValue(path, out var value) && value.IsValueCreated ? value.Value : null;

    private static ImageSource? Read(string path)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref id, out var factory) == 0 && factory is not null)
        {
            try
            {
                // Request the Shell's high-resolution app icon rather than the file thumbnail.
                if (factory.GetImage(new NativeSize { Width = 96, Height = 96 }, 0x5, out var bitmap) == 0 && bitmap != 0)
                {
                    try
                    {
                        var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        image.Freeze();
                        return image;
                    }
                    finally { DeleteObject(bitmap); }
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }

        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or System.ComponentModel.Win32Exception) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid interfaceId, out IShellItemImageFactory? factory);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint bitmap);
}

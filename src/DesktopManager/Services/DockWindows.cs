using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopManager.Services;

internal static class DockWindows
{
    internal sealed record AppWindow(nint Handle, string Path, string Title);

    internal static List<AppWindow> List()
    {
        var windows = new List<AppWindow>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || GetWindow(window, 4) != 0 || (GetWindowLong(window, -20) & 0x80) != 0 ||
                (DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) ||
                IsDesktopShellWindow(window)) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(window, title, title.Capacity) == 0) return true;
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId || pid == 0) return true;
            var process = OpenProcess(0x1000, false, pid);
            if (process == 0) return true;
            try
            {
                var path = new StringBuilder(1024);
                var size = path.Capacity;
                if (QueryFullProcessImageName(process, 0, path, ref size))
                    windows.Add(new AppWindow(window, path.ToString(), title.ToString()));
            }
            finally { CloseHandle(process); }
            return true;
        }, 0);
        return windows;
    }

    internal static bool IsCurrentProcessWindow(nint window)
    {
        GetWindowThreadProcessId(window, out var processId);
        return processId == Environment.ProcessId;
    }

    internal static nint ForegroundWindow => GetForegroundWindow();

    internal static void RequestClose(nint window) => PostMessage(window, 0x0010, 0, 0);

    internal static bool ForceQuit(nint window, string expectedPath)
    {
        GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!string.Equals(process.MainModule?.FileName, expectedPath, StringComparison.OrdinalIgnoreCase)) return false;
            process.Kill();
            return true;
        }
        catch (InvalidOperationException) { return true; }
        catch (ArgumentException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    internal static void Minimize(nint window) => ShowWindowAsync(window, 6);

    internal static void ToggleMaximized(nint window)
    {
        ShowWindowAsync(window, IsZoomed(window) ? 9 : 3);
        SetForegroundWindow(window);
    }

    internal static void Activate(nint window)
    {
        if (IsIconic(window)) ShowWindowAsync(window, 9);
        SetForegroundWindow(window);
    }

    internal static bool CoversScreen(System.Drawing.Rectangle bounds)
    {
        var window = GetForegroundWindow();
        if (window == 0 || IsIconic(window) || IsZoomed(window) || !GetWindowRect(window, out var rect)) return false;
        GetWindowThreadProcessId(window, out var foregroundPid);
        if (foregroundPid == Environment.ProcessId) return false;
        if (IsDesktopShellWindow(window)) return false;
        return rect.Left <= bounds.Left && rect.Top <= bounds.Top && rect.Right >= bounds.Right && rect.Bottom >= bounds.Bottom;
    }

    private static bool IsDesktopShellWindow(nint window)
    {
        var className = new StringBuilder(64);
        GetClassName(window, className, className.Capacity);
        return className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder title, int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rectangle);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int length);
}

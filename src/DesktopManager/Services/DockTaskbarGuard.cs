using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopManager.Services;

internal sealed class DockTaskbarGuard : IDisposable
{
    private readonly EventWaitHandle _stop;
    private readonly Process _worker;
    private readonly HashSet<nint> _initialBars;

    public bool Running => !_worker.HasExited;

    public event EventHandler Exited
    {
        add
        {
            _worker.Exited += value;
            _worker.EnableRaisingEvents = true;
        }
        remove => _worker.Exited -= value;
    }

    public DockTaskbarGuard()
    {
        _initialBars = VisibleTaskbars();
        var token = $"Local\\DesktopManagerDock-{Guid.NewGuid():N}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, token + "-ready");
        _stop = new EventWaitHandle(false, EventResetMode.ManualReset, token + "-stop");
        Process? worker = null;
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(DockTaskbarGuard).Assembly.Location);
            foreach (var arg in new[] { "--dock-taskbar-guard", Environment.ProcessId.ToString(), token })
                start.ArgumentList.Add(arg);
            worker = Process.Start(start) ?? throw new InvalidOperationException();
            if (!ready.WaitOne(3000) || worker.HasExited)
                throw new InvalidOperationException("The taskbar recovery process did not start.");
            _worker = worker;
        }
        catch
        {
            _stop.Set();
            worker?.Dispose();
            _stop.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _stop.Set();
        if (!_worker.WaitForExit(1500) || _worker.ExitCode != 0)
            foreach (var bar in _initialBars)
                if (IsTaskbar(bar)) ShowWindowAsync(bar, 8);
        _worker.Dispose();
        _stop.Dispose();
    }

    public static void Run(int parentId, string token)
    {
        using var parent = Process.GetProcessById(parentId);
        using var stop = EventWaitHandle.OpenExisting(token + "-stop");
        using var ready = EventWaitHandle.OpenExisting(token + "-ready");
        var hidden = new HashSet<nint>();
        try
        {
            ready.Set();
            while (!parent.HasExited && !stop.WaitOne(0))
            {
                foreach (var bar in VisibleTaskbars())
                {
                    hidden.Add(bar);
                    ShowWindowAsync(bar, 0);
                }
                stop.WaitOne(200);
            }
        }
        finally
        {
            foreach (var bar in hidden)
                if (IsTaskbar(bar)) ShowWindowAsync(bar, 8);
        }
    }

    private static HashSet<nint> VisibleTaskbars()
    {
        var bars = new HashSet<nint>();
        var primary = FindWindow("Shell_TrayWnd", null);
        if (primary != 0 && IsWindowVisible(primary)) bars.Add(primary);
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && IsTaskbar(window)) bars.Add(window);
            return true;
        }, 0);
        return bars;
    }

    private static bool IsTaskbar(nint window)
    {
        var name = new System.Text.StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        return name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    private delegate bool EnumCallback(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, System.Text.StringBuilder name, int count);
}

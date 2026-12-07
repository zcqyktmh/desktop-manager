using System.Configuration;
using System.Data;
using System.Windows;
using System.Threading;
using WpfApplication = System.Windows.Application;

namespace DesktopManager;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : WpfApplication
{
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args is ["--dock-taskbar-guard", var id, var token] && int.TryParse(id, out var parent))
        {
            var result = 0;
            try { Services.DockTaskbarGuard.Run(parent, token); }
            catch (Exception) { result = 1; }
            Shutdown(result);
            return;
        }

        DesktopManager.Services.DesktopItemDiscovery.WriteStartupStage($"OnStartup: args=[{string.Join(" ", e.Args)}]");
        _instanceMutex = new Mutex(initiallyOwned: true, "Local\\DesktopManagerApp", out var createdNew);
        if (!createdNew)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            DesktopManager.Services.DesktopItemDiscovery.WriteStartupStage("OnStartup: another instance owns the mutex, shutting down");
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var startInTray = e.Args.Any(arg => string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow(startInTray);
        MainWindow = window;
        if (!window.DesktopLayerReady) Shutdown();
        else window.Show();
        DesktopManager.Services.DesktopItemDiscovery.WriteStartupStage($"OnStartup: ready={window.DesktopLayerReady}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (MainWindow is MainWindow desktopWindow) desktopWindow.ShutdownDesktopLayer();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}


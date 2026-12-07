using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DesktopManager;

internal sealed class DockAppPicker : Window
{
    internal sealed record ApplicationEntry(string Name, string Path);
    private sealed record LaunchTile(string Name, string Path, Func<string, ImageSource?> ReadIcon)
    {
        public ImageSource? Icon => ReadIcon(Path);
    }

    private readonly List<ApplicationEntry> _entries;
    private readonly ListBox _apps = new();
    private readonly TextBox _search = new();
    private readonly bool _pin;
    private readonly Func<string, ImageSource?> _readIcon;
    public string? SelectedPath { get; private set; }

    public DockAppPicker(bool pin, IEnumerable<ApplicationEntry> running, Func<string, ImageSource?> readIcon)
    {
        _pin = pin;
        _readIcon = readIcon;
        Title = pin ? "选择要固定的应用" : "启动台";
        Width = 630;
        Height = 510;
        MinWidth = 420;
        MinHeight = 330;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "AppBackground");
        SetResourceReference(ForegroundProperty, "PrimaryText");

        _entries = KnownApplications().Concat(running)
            .DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var layout = new DockPanel { Margin = new Thickness(22) };
        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        layout.Children.Add(heading);
        _search.Margin = new Thickness(0, 0, 0, 12);
        _search.Padding = new Thickness(9, 7, 9, 7);
        AutomationProperties.SetName(_search, "搜索应用");
        _search.ToolTip = "输入应用名称搜索";
        _search.TextChanged += (_, _) => Refresh();
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down) return;
            _apps.Focus();
            e.Handled = true;
        };
        DockPanel.SetDock(_search, Dock.Top);
        layout.Children.Add(_search);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        if (pin)
        {
            var browse = new Button { Content = "浏览…", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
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
        controls.Children.Add(confirm);
        DockPanel.SetDock(controls, Dock.Bottom);
        layout.Children.Add(controls);
        if (pin) _apps.MouseDoubleClick += (_, _) => Confirm();
        else _apps.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(_apps, source) is not ListBoxItem { Content: LaunchTile tile }) return;
            _apps.SelectedItem = tile;
            Confirm();
        };
        _apps.SelectionChanged += (_, _) => confirm.IsEnabled = _apps.SelectedItem is not null;
        if (pin) _apps.DisplayMemberPath = nameof(ApplicationEntry.Name);
        else ConfigureLaunchGrid();
        layout.Children.Add(_apps);
        Content = layout;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => _search.Focus();
        Refresh();
    }

    private void Refresh()
    {
        var filtered = _entries.Where(app => app.Name.Contains(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
        _apps.ItemsSource = _pin ? (System.Collections.IEnumerable)filtered.ToArray() :
            filtered.Select(app => new LaunchTile(app.Name, app.Path, _readIcon)).ToArray();
        _apps.SelectedIndex = _apps.Items.Count > 0 ? 0 : -1;
    }

    private void Confirm()
    {
        SelectedPath = _apps.SelectedItem switch { ApplicationEntry app => app.Path, LaunchTile tile => tile.Path, _ => null };
        if (SelectedPath is null) return;
        DialogResult = true;
    }

    private void ConfigureLaunchGrid()
    {
        _apps.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        ScrollViewer.SetHorizontalScrollBarVisibility(_apps, ScrollBarVisibility.Disabled);
        var tile = new FrameworkElementFactory(typeof(StackPanel));
        tile.SetValue(WidthProperty, 103.0);
        tile.SetValue(MarginProperty, new Thickness(0, 7, 0, 7));
        var basePlate = new FrameworkElementFactory(typeof(Border));
        basePlate.SetValue(WidthProperty, 48.0);
        basePlate.SetValue(HeightProperty, 48.0);
        basePlate.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        basePlate.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(122, 145, 177)));
        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetValue(MarginProperty, new Thickness(5));
        icon.SetBinding(Image.SourceProperty, new Binding(nameof(LaunchTile.Icon)));
        basePlate.AppendChild(icon);
        tile.AppendChild(basePlate);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        label.SetValue(MarginProperty, new Thickness(2, 6, 2, 0));
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(LaunchTile.Name)));
        label.SetBinding(ToolTipProperty, new Binding(nameof(LaunchTile.Name)));
        tile.AppendChild(label);
        _apps.ItemTemplate = new DataTemplate { VisualTree = tile };
    }

    private static IEnumerable<ApplicationEntry> KnownApplications()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var directory = Environment.GetFolderPath(folder);
            if (!Directory.Exists(directory)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var path in Directory.EnumerateFiles(directory, "*.lnk", options))
                yield return new ApplicationEntry(System.IO.Path.GetFileNameWithoutExtension(path), path);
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
}

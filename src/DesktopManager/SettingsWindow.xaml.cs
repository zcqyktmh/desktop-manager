using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using DesktopManager.Models;
using DesktopManager.Services;
using Microsoft.Win32;

namespace DesktopManager;

public partial class SettingsWindow : Window
{
    private readonly AppState _state;
    private readonly StartupService _startup;
    private readonly AppDataStore _store;
    private readonly Action _save;
    private readonly Action _exit;
    private readonly Action<string?> _wallpaperChanged;
    private readonly Action _opacityChanged;
    private readonly bool _useEnglish;

    private sealed record Choice(string Value, string Label);

    public SettingsWindow(AppState state, StartupService startup, AppDataStore store, Action save, Action exit, Action<string?> wallpaperChanged, Action opacityChanged, Func<bool, bool>? setDockEnabled = null)
    {
        InitializeComponent();
        _state = state; _startup = startup; _store = store; _save = save; _exit = exit; _wallpaperChanged = wallpaperChanged; _opacityChanged = opacityChanged;
        var language = state.SettingsLanguage is "en" or "zh-Hans" ? state.SettingsLanguage : "System";
        _useEnglish = language == "en" || (language == "System" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh");
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/{typeof(SettingsWindow).Assembly.GetName().Name};component/{(_useEnglish ? "SettingsStringsEnglish.xaml" : "SettingsStringsSimplifiedChinese.xaml")}", UriKind.Relative)
        });
        SetChoices(LanguagePicker, language,
            new("System", Translate("跟随 Windows", "Follow Windows")), new("zh-Hans", "简体中文"), new("en", "English"));
        LanguagePicker.SelectionChanged += (_, _) =>
        {
            if (LanguagePicker.SelectedValue is not string value) return;
            _state.SettingsLanguage = value;
            _save();
        };
        SetChoices(ThemePicker, state.Theme is "Light" or "Dark" ? state.Theme : "System",
            new("System", Translate("跟随 Windows", "Follow Windows")),
            new("Light", Translate("浅色", "Light")), new("Dark", Translate("深色", "Dark")));
        DockCheck.IsChecked = state.DockEnabled;
        DockCheck.IsEnabled = setDockEnabled is not null;
        DockCheck.Click += (_, _) => DockCheck.IsChecked = setDockEnabled?.Invoke(DockCheck.IsChecked == true) ?? false;
        DockAlwaysVisibleCheck.IsChecked = state.DockAlwaysVisible;
        DockAlwaysVisibleCheck.Click += (_, _) =>
        {
            _state.DockAlwaysVisible = DockAlwaysVisibleCheck.IsChecked == true;
            _save();
        };
        DockSizeSlider.Value = Math.Clamp(state.DockSize, 32, 72);
        DockSizeValue.Text = $"{(int)DockSizeSlider.Value} px";
        DockSizeSlider.ValueChanged += (_, _) =>
        {
            _state.DockSize = (int)DockSizeSlider.Value;
            DockSizeValue.Text = $"{_state.DockSize} px";
        };
        DockSizeSlider.PreviewMouseLeftButtonUp += (_, _) => _save();
        DockSizeSlider.PreviewKeyUp += (_, _) => _save();
        DockSizeSlider.LostKeyboardFocus += (_, _) => _save();
        LaunchpadHideSystemAppsCheck.IsChecked = state.LaunchpadHideSystemApps;
        LaunchpadHideSystemAppsCheck.Click += (_, _) =>
        {
            _state.LaunchpadHideSystemApps = LaunchpadHideSystemAppsCheck.IsChecked == true;
            _save();
        };
        LaunchpadAutoOrganizeCheck.IsChecked = state.LaunchpadAutoOrganize;
        LaunchpadAutoOrganizeCheck.Click += (_, _) =>
        {
            _state.LaunchpadAutoOrganize = LaunchpadAutoOrganizeCheck.IsChecked == true;
            _save();
        };
        SetChoices(DockRepeatClickPicker, state.DockRepeatClickAction is "Activate" or "Maximize" ? state.DockRepeatClickAction : "Minimize",
            new("Minimize", Translate("最小化", "Minimize")),
            new("Maximize", Translate("最大化 / 还原", "Maximize / restore")),
            new("Activate", Translate("保持当前窗口", "Keep window active")));
        DockRepeatClickPicker.SelectionChanged += (_, _) =>
        {
            if (DockRepeatClickPicker.SelectedValue is not string action) return;
            _state.DockRepeatClickAction = action;
            _save();
        };
        LaunchpadIconSizeSlider.Value = Math.Clamp(state.LaunchpadIconSize, 48, 88);
        LaunchpadIconSizeValue.Text = $"{(int)LaunchpadIconSizeSlider.Value} px";
        LaunchpadIconSizeSlider.ValueChanged += (_, _) =>
        {
            _state.LaunchpadIconSize = (int)LaunchpadIconSizeSlider.Value;
            LaunchpadIconSizeValue.Text = $"{_state.LaunchpadIconSize} px";
        };
        LaunchpadIconSizeSlider.PreviewMouseLeftButtonUp += (_, _) => _save();
        LaunchpadIconSizeSlider.PreviewKeyUp += (_, _) => _save();
        LaunchpadIconSizeSlider.LostKeyboardFocus += (_, _) => _save();
        StartupCheck.IsChecked = state.StartWithWindows;
        TrayCheck.IsChecked = state.CloseToTray;
        SystemInfoCardCheck.IsChecked = state.SystemInfoCardEnabled;
        ShowCpuCheck.IsChecked = state.SystemInfoShowCpu;
        ShowMemoryCheck.IsChecked = state.SystemInfoShowMemory;
        ShowCpuTemperatureCheck.IsChecked = state.SystemInfoShowCpuTemperature;
        ShowGpuTemperatureCheck.IsChecked = state.SystemInfoShowGpuTemperature;
        ShowSystemDriveCheck.IsChecked = state.SystemInfoShowSystemDrive;
        WeatherCardCheck.IsChecked = state.WeatherCardEnabled;
        WeatherCityBox.Text = state.WeatherCity;
        TodoCardCheck.IsChecked = state.TodoCardEnabled;
        state.DesktopIconSize = Math.Clamp(state.DesktopIconSize, 32, 80);
        IconSizeSlider.Value = state.DesktopIconSize;
        UpdateIconSizeDescription(state.DesktopIconSize);
        IconSizeSlider.ValueChanged += (_, e) =>
        {
            var size = (int)e.NewValue;
            IconSizeValue.Text = Translate($"{size} 像素", $"{size} px");
            UpdateIconSizeDescription(size);
        };
        CardOpacitySlider.Value = Math.Clamp(state.CardBackgroundOpacity, 20, 100);
        CardOpacityValue.Text = $"{(int)CardOpacitySlider.Value}%";
        CardOpacitySlider.ValueChanged += (_, e) =>
        {
            _state.CardBackgroundOpacity = (int)e.NewValue;
            CardOpacityValue.Text = $"{_state.CardBackgroundOpacity}%";
            _opacityChanged();
        };
        CardOpacitySlider.PreviewMouseLeftButtonUp += (_, _) => _save();
        CardOpacitySlider.LostKeyboardFocus += (_, _) => _save();
        ThemePicker.SelectionChanged += Theme_Changed;
        StartupCheck.Click += Startup_Click;
        TrayCheck.Click += (_, _) => { _state.CloseToTray = TrayCheck.IsChecked == true; _save(); };
        SystemInfoCardCheck.Click += (_, _) => { _state.SystemInfoCardEnabled = SystemInfoCardCheck.IsChecked == true; _save(); };
        ShowCpuCheck.Click += (_, _) => { _state.SystemInfoShowCpu = ShowCpuCheck.IsChecked == true; _save(); };
        ShowMemoryCheck.Click += (_, _) => { _state.SystemInfoShowMemory = ShowMemoryCheck.IsChecked == true; _save(); };
        ShowCpuTemperatureCheck.Click += (_, _) => { _state.SystemInfoShowCpuTemperature = ShowCpuTemperatureCheck.IsChecked == true; _save(); };
        ShowGpuTemperatureCheck.Click += (_, _) => { _state.SystemInfoShowGpuTemperature = ShowGpuTemperatureCheck.IsChecked == true; _save(); };
        ShowSystemDriveCheck.Click += (_, _) => { _state.SystemInfoShowSystemDrive = ShowSystemDriveCheck.IsChecked == true; _save(); };
        WeatherCardCheck.Click += (_, _) => { _state.WeatherCardEnabled = WeatherCardCheck.IsChecked == true; _save(); };
        TodoCardCheck.Click += (_, _) => { _state.TodoCardEnabled = TodoCardCheck.IsChecked == true; _state.TodoCardPreferenceInitialized = true; _save(); };
        WeatherCityBox.TextChanged += (_, _) => { _state.WeatherCity = WeatherCityBox.Text.Trim(); _save(); };
        BackupButton.Click += (_, _) => ExportBackup();
        UpdateWallpaperDescription();
        WallpaperLibraryButton.Click += (_, _) => OpenWallpaperLibrary();
        ChooseWallpaperButton.Click += (_, _) => ChooseWallpaper();
        SetChoices(AutoWallpaperStylePicker, state.AutoWallpaperStyle,
            new("风景", Translate("风景", "Landscape")), new("自然", Translate("自然", "Nature")),
            new("星空", Translate("星空", "Night sky")), new("海洋", Translate("海洋", "Ocean")),
            new("城市", Translate("城市", "City")), new("自定义关键词", Translate("自定义关键词", "Custom keywords")));
        AutoWallpaperIntervalPicker.ItemsSource = new[]
        {
            new { Label = Translate("每 15 分钟", "Every 15 minutes"), Minutes = 15 },
            new { Label = Translate("每 30 分钟", "Every 30 minutes"), Minutes = 30 },
            new { Label = Translate("每 1 小时", "Every hour"), Minutes = 60 },
            new { Label = Translate("每 3 小时", "Every 3 hours"), Minutes = 180 },
            new { Label = Translate("每 6 小时", "Every 6 hours"), Minutes = 360 },
            new { Label = Translate("每 12 小时", "Every 12 hours"), Minutes = 720 },
            new { Label = Translate("每天", "Daily"), Minutes = 1440 }
        };
        AutoWallpaperIntervalPicker.DisplayMemberPath = "Label";
        AutoWallpaperIntervalPicker.SelectedValuePath = "Minutes";
        AutoWallpaperIntervalPicker.SelectedValue = state.AutoWallpaperIntervalMinutes;
        AutoWallpaperCheck.IsChecked = state.AutoWallpaperEnabled;
        AutoWallpaperCustomQueryBox.Text = state.AutoWallpaperCustomQuery;
        UpdateCustomWallpaperQueryVisibility();
        AutoWallpaperStylePicker.SelectionChanged += (_, _) =>
        {
            if (AutoWallpaperStylePicker.SelectedValue is string style) _state.AutoWallpaperStyle = style;
            UpdateCustomWallpaperQueryVisibility();
            _save();
        };
        AutoWallpaperIntervalPicker.SelectionChanged += (_, _) =>
        {
            if (AutoWallpaperIntervalPicker.SelectedValue is int minutes) _state.AutoWallpaperIntervalMinutes = minutes;
            _save();
        };
        AutoWallpaperCheck.Click += (_, _) => { _state.AutoWallpaperEnabled = AutoWallpaperCheck.IsChecked == true; _save(); };
        AutoWallpaperCustomQueryBox.TextChanged += (_, _) => { _state.AutoWallpaperCustomQuery = AutoWallpaperCustomQueryBox.Text.Trim(); _save(); };
        ResetWallpaperButton.Click += (_, _) =>
        {
            _state.WallpaperPath = "";
            _state.WallpaperTitle = "";
            _state.WallpaperAuthor = "";
            _state.WallpaperLicense = "";
            _state.WallpaperSourceUrl = "";
            UpdateWallpaperDescription();
            _save();
            _wallpaperChanged(null);
        };
    }

    private string Translate(string chinese, string english) => _useEnglish ? english : chinese;

    private static void SetChoices(ComboBox picker, string selectedValue, params Choice[] choices)
    {
        picker.DisplayMemberPath = nameof(Choice.Label);
        picker.SelectedValuePath = nameof(Choice.Value);
        picker.ItemsSource = choices;
        picker.SelectedValue = selectedValue;
    }

    private void UpdateCustomWallpaperQueryVisibility() =>
        CustomWallpaperQueryRow.Visibility = string.Equals(AutoWallpaperStylePicker.SelectedValue as string, "自定义关键词", StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ThemePicker.SelectedValue is not string value) return;
        _state.Theme = value;
        ThemeService.Apply(_state.Theme); _save();
    }

    private void UpdateIconSizeDescription(int size)
    {
        IconSizeValue.Text = Translate($"{size} 像素", $"{size} px");
        IconSizeDescription.Text = Translate("调整桌面分组中图标的显示大小", "Adjust icon size in desktop groups");
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        var requested = StartupCheck.IsChecked == true;
        try { _startup.SetEnabled(requested); _state.StartWithWindows = requested; _save(); }
        catch (Exception ex) { StartupCheck.IsChecked = _state.StartWithWindows; MessageBox.Show(this, Translate($"无法更新启动设置：{ex.Message}", $"Could not update startup settings: {ex.Message}"), Translate("桌面管家", "Desktop Manager"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void ExportBackup()
    {
        var dialog = new SaveFileDialog { Title = Translate("导出桌面管家备份", "Export Desktop Manager backup"), Filter = Translate("JSON 文件 (*.json)|*.json", "JSON files (*.json)|*.json"), DefaultExt = ".json", FileName = Translate($"桌面管家备份-{DateTime.Now:yyyyMMdd}.json", $"DesktopManager-backup-{DateTime.Now:yyyyMMdd}.json") };
        if (dialog.ShowDialog(this) != true) return;
        try { _store.Save(_state); File.Copy(_store.DataFile, dialog.FileName, true); MessageBox.Show(this, Translate("备份已导出。", "Backup exported."), Translate("桌面管家", "Desktop Manager"), MessageBoxButton.OK, MessageBoxImage.Information); }
        catch (Exception ex) { MessageBox.Show(this, Translate($"导出失败：{ex.Message}", $"Export failed: {ex.Message}"), Translate("桌面管家", "Desktop Manager"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void ChooseWallpaper()
    {
        var dialog = new OpenFileDialog
        {
            Title = Translate("选择桌面壁纸", "Choose desktop wallpaper"),
            Filter = Translate("图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*", "Image files|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|All files|*.*"),
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(dialog.FileName, UriKind.Absolute);
            image.EndInit();
            _state.WallpaperPath = dialog.FileName;
            _state.WallpaperTitle = "";
            _state.WallpaperAuthor = "";
            _state.WallpaperLicense = "";
            _state.WallpaperSourceUrl = "";
            UpdateWallpaperDescription();
            _save();
            _wallpaperChanged(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Translate($"无法读取这张图片：{ex.Message}", $"Could not read this image: {ex.Message}"), Translate("设置壁纸", "Set wallpaper"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenWallpaperLibrary()
    {
        var library = new WallpaperLibraryWindow { Owner = this };
        if (library.ShowDialog() != true || library.SelectedWallpaper is not { } wallpaper || library.SelectedWallpaperPath is not { } path) return;
        _state.WallpaperPath = path;
        _state.WallpaperTitle = wallpaper.Title;
        _state.WallpaperAuthor = wallpaper.Author;
        _state.WallpaperLicense = wallpaper.License;
        _state.WallpaperSourceUrl = wallpaper.DescriptionUrl;
        UpdateWallpaperDescription();
        _save();
        _wallpaperChanged(path);
    }

    private void UpdateWallpaperDescription()
    {
        WallpaperPathText.Text = string.IsNullOrWhiteSpace(_state.WallpaperPath)
            ? Translate("使用 Windows 当前壁纸", "Use the current Windows wallpaper")
            : string.IsNullOrWhiteSpace(_state.WallpaperTitle)
                ? _state.WallpaperPath
                : $"{_state.WallpaperTitle} · {_state.WallpaperLicense}";
        WallpaperPathText.ToolTip = string.IsNullOrWhiteSpace(_state.WallpaperAuthor)
            ? _state.WallpaperPath
            : Translate($"作者：{_state.WallpaperAuthor}\n许可：{_state.WallpaperLicense}\n来源：{_state.WallpaperSourceUrl}", $"Author: {_state.WallpaperAuthor}\nLicense: {_state.WallpaperLicense}\nSource: {_state.WallpaperSourceUrl}");
    }

    private void Exit_Click(object sender, RoutedEventArgs e) { Close(); _exit(); }
    private void Done_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _save();
        if (_state.DesktopIconSize != (int)IconSizeSlider.Value)
        {
            _state.DesktopIconSize = (int)IconSizeSlider.Value;
            _save();
        }
        base.OnClosed(e);
    }
}

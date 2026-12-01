using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using DesktopManager.Services;

namespace DesktopManager;

public partial class WallpaperLibraryWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private bool _loading;
    public WallpaperSearchResult? SelectedWallpaper { get; private set; }
    public string? SelectedWallpaperPath { get; private set; }

    public WallpaperLibraryWindow()
    {
        InitializeComponent();
        Closed += (_, _) => _lifetime.Cancel();
        Loaded += async (_, _) => await SearchWallpapersAsync("landscape wallpaper panorama");
    }

    private async void Search_Click(object sender, RoutedEventArgs e) =>
        await SearchWallpapersAsync(string.IsNullOrWhiteSpace(SearchBox.Text) ? "landscape wallpaper panorama" : SearchBox.Text.Trim());

    private async void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string query }) return;
        SearchBox.Text = query;
        await SearchWallpapersAsync(query);
    }

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SearchWallpapersAsync(string.IsNullOrWhiteSpace(SearchBox.Text) ? "landscape wallpaper panorama" : SearchBox.Text.Trim());
    }

    private async Task SearchWallpapersAsync(string query)
    {
        if (_loading) return;
        _loading = true;
        BusyBar.Visibility = Visibility.Visible;
        SearchControls.IsEnabled = PresetButtons.IsEnabled = false;
        EmptyText.Text = "正在搜索壁纸…";
        StatusText.Text = "";
        Results.ItemsSource = null;
        try
        {
            var wallpapers = (await WallpaperLibraryService.SearchAsync(query, _lifetime.Token)).Take(18).ToArray();
            var cards = new ObservableCollection<WallpaperSearchResult>(wallpapers);
            Results.ItemsSource = cards;
            EmptyText.Text = wallpapers.Length == 0 ? "没有匹配的壁纸" : "";
            StatusText.Text = wallpapers.Length == 0
                ? "没有找到横向高清图片，试试更短的英文关键词。"
                : $"找到 {wallpapers.Length} 张横向高清图片，正在载入预览…";
            using var throttle = new SemaphoreSlim(6, 6);
            await Task.WhenAll(wallpapers.Select(async (wallpaper, index) =>
            {
                await throttle.WaitAsync(_lifetime.Token);
                try
                {
                    var thumbnail = await WallpaperLibraryService.LoadThumbnailAsync(wallpaper.ThumbnailUrl, _lifetime.Token);
                    if (thumbnail is not null) cards[index] = wallpaper with { Thumbnail = thumbnail };
                }
                finally { throttle.Release(); }
            }));
            StatusText.Text = wallpapers.Length == 0
                ? "没有找到横向高清图片，试试更短的英文关键词。"
                : $"已载入 {wallpapers.Length} 张壁纸 · 选择后会下载到本机";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            EmptyText.Text = "暂时无法加载壁纸，请重新搜索。";
            StatusText.Text = ex.Message;
        }
        finally
        {
            BusyBar.Visibility = Visibility.Collapsed;
            SearchControls.IsEnabled = PresetButtons.IsEnabled = true;
            _loading = false;
        }
    }

    private async void SelectWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WallpaperSearchResult wallpaper }) return;
        Results.IsEnabled = false;
        StatusText.Text = $"正在下载“{wallpaper.Title}”…";
        try
        {
            SelectedWallpaperPath = await WallpaperLibraryService.DownloadAsync(wallpaper, _lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            SelectedWallpaper = wallpaper;
            DialogResult = true;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested) return;
            Results.IsEnabled = true;
            StatusText.Text = "下载失败，请检查网络后重试。";
            MessageBox.Show(this, $"无法下载这张壁纸：{ex.Message}", "壁纸库", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenSource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WallpaperSearchResult wallpaper }) return;
        Process.Start(new ProcessStartInfo(wallpaper.DescriptionUrl) { UseShellExecute = true });
    }

}

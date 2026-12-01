using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DesktopManager.Models;
using DesktopManager.Services;

namespace DesktopManager;

public partial class BookmarkManagerWindow : Window
{
    private readonly AppState _state;
    private readonly Action _save;

    public BookmarkManagerWindow(AppState state, Action save)
    {
        InitializeComponent();

        _state = state;
        _save = save;
        Closed += (_, _) => _save();
        Loaded += (_, _) => SearchBox.Focus();
        RenderRows();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RenderRows();

    private void RenderRows()
    {
        if (Rows is null) return;
        Rows.Children.Clear();
        var query = SearchBox.Text.Trim();
        var items = _state.Bookmarks.Where(bookmark => string.IsNullOrWhiteSpace(query) ||
            bookmark.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            bookmark.Url.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            bookmark.Folder.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(bookmark => bookmark.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        foreach (var bookmark in items) Rows.Children.Add(CreateRow(bookmark));
        EmptyText.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = query.Length == 0 ? "暂无书签，可添加网址或从浏览器导入。" : "没有找到匹配的书签";
        UpdateCount(items.Length);
    }

    private void UpdateCount(int matches)
    {
        var summary = $"共 {_state.Bookmarks.Count} 个书签，{_state.Bookmarks.Count(item => item.ShowOnHome)} 个显示在桌面";
        CountText.Text = string.IsNullOrWhiteSpace(SearchBox.Text) ? summary : $"找到 {matches} 个  ·  {summary}";
    }

    private UIElement CreateRow(Bookmark bookmark)
    {
        var grid = new Grid { MinHeight = 62, Margin = new Thickness(16, 0, 16, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        meta.Children.Add(new TextBlock { Text = bookmark.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, ToolTip = bookmark.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        var url = new TextBlock { Text = bookmark.Url, FontSize = 12, ToolTip = bookmark.Url, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        url.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryText");
        meta.Children.Add(url);
        grid.Children.Add(meta);

        var folder = new TextBlock { Text = bookmark.Folder, FontSize = 12, Margin = new Thickness(0, 0, 8, 0), ToolTip = bookmark.Folder, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        folder.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryText");
        Grid.SetColumn(folder, 1);
        grid.Children.Add(folder);

        var check = new CheckBox { IsChecked = bookmark.ShowOnHome, Width = 38, MinHeight = 34, Padding = new Thickness(6), VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "在桌面显示此书签" };
        AutomationProperties.SetName(check, $"在桌面显示 {bookmark.Name}");
        void SetDesktopVisibility(object sender, RoutedEventArgs e)
        {
            bookmark.ShowOnHome = check.IsChecked == true;
            _save();
            UpdateCount(Rows.Children.Count);
        }
        check.Checked += SetDesktopVisibility;
        check.Unchecked += SetDesktopVisibility;
        Grid.SetColumn(check, 2);
        grid.Children.Add(check);

        var action = new Button { Content = "⋯", Width = 34, Height = 30, Style = (Style)FindResource("SecondaryButtonStyle"), Padding = new Thickness(0), ToolTip = "编辑或删除书签" };
        AutomationProperties.SetName(action, $"{bookmark.Name} 的更多操作");
        var menu = new ContextMenu { PlacementTarget = action, Placement = PlacementMode.Bottom };
        var edit = new MenuItem { Header = "编辑" }; edit.Click += (_, _) => Edit(bookmark);
        var remove = new MenuItem { Header = "删除收藏" }; remove.Click += (_, _) => Delete(bookmark);
        menu.Items.Add(edit); menu.Items.Add(remove);
        action.ContextMenu = menu;
        action.Click += (_, _) => menu.IsOpen = true;
        Grid.SetColumn(action, 3);
        grid.Children.Add(action);
        var row = new Border { Child = grid, BorderThickness = new Thickness(0, 0, 0, 1) };
        row.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
        return row;
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }
    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new BookmarkDialog { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        if (dialog.ShowDialog() != true || dialog.Result is not { } item) return;
        _state.Bookmarks.Add(item); _save(); RenderRows();
    }

    private void ImportBrowser_Click(object sender, RoutedEventArgs e)
    {
        var sources = BrowserBookmarkImporter.DiscoverSources();
        if (sources.Count == 0)
        {
            MessageBox.Show(this, "没有发现 Chrome、Edge、Brave、Vivaldi 或 Opera 的本地书签。", "导入浏览器书签", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new BrowserBookmarkImportWindow(sources) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.ImportedBookmarks.Count == 0) return;

        var knownUrls = new HashSet<string>(_state.Bookmarks.Select(item => BrowserBookmarkImporter.NormalizeUrl(item.Url)), StringComparer.Ordinal);
        var imported = 0;
        var duplicates = 0;
        foreach (var bookmark in dialog.ImportedBookmarks)
        {
            if (!knownUrls.Add(BrowserBookmarkImporter.NormalizeUrl(bookmark.Url)))
            {
                duplicates++;
                continue;
            }
            _state.Bookmarks.Add(bookmark);
            imported++;
        }

        if (imported > 0) _save();
        RenderRows();
        MessageBox.Show(this, $"已导入 {imported} 个书签，跳过 {duplicates} 个重复网址。", "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Edit(Bookmark bookmark)
    {
        var dialog = new BookmarkDialog(bookmark) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        if (dialog.ShowDialog() != true || dialog.Result is not { } item) return;
        bookmark.Name = item.Name; bookmark.Url = item.Url; bookmark.Folder = item.Folder; bookmark.ShowOnHome = item.ShowOnHome;
        _save(); RenderRows();
    }

    private void Delete(Bookmark bookmark)
    {
        if (MessageBox.Show(this, $"从收藏库删除“{bookmark.Name}”？", "删除收藏", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _state.Bookmarks.Remove(bookmark); _save(); RenderRows();
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();

}

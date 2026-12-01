using System.Windows;
using DesktopManager.Models;

namespace DesktopManager;

public partial class BookmarkDialog : Window
{
    public Bookmark? Result { get; private set; }

    public BookmarkDialog(Bookmark? existing = null)
    {
        InitializeComponent();
        if (existing is not null)
        {
            Title = "编辑网址";
            NameBox.Text = existing.Name;
            UrlBox.Text = existing.Url;
            FolderBox.Text = existing.Folder;
            ShowOnHomeBox.IsChecked = existing.ShowOnHome;
            Result = new Bookmark { Id = existing.Id };
        }
        Loaded += (_, _) => NameBox.Focus();
        NameBox.TextChanged += (_, _) => ValidationText.Visibility = Visibility.Collapsed;
        UrlBox.TextChanged += (_, _) => ValidationText.Visibility = Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var urlText = UrlBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) { ShowError("请输入显示名称。", NameBox); return; }
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        { ShowError("请输入以 http:// 或 https:// 开头的有效网址。", UrlBox); return; }

        Result = new Bookmark
        {
            Id = Result?.Id ?? Guid.NewGuid(),
            Name = name,
            Url = uri.AbsoluteUri,
            Folder = string.IsNullOrWhiteSpace(FolderBox.Text) ? "未分类" : FolderBox.Text.Trim(),
            ShowOnHome = ShowOnHomeBox.IsChecked == true
        };
        DialogResult = true;
    }

    private void ShowError(string message, System.Windows.Controls.TextBox field)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
        field.Focus();
    }
}

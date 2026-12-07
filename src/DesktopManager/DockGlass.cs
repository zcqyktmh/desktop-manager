using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace DesktopManager;

internal static class DockGlass
{
    public static readonly FontFamily Typeface = new("SF Pro Text, SF Pro Display, Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
    public static readonly Brush Rim = Solid(0x91FFFFFF);
    public static readonly Brush Ink = Solid(0xFF17263D);
    public static readonly Brush Frost = Gradient(0xEDFDFEFF, 0xBDD9E4F5);
    public static readonly Brush Panel = Gradient(0xE62F405A, 0xDF18253D);
    public static readonly Brush Preview = Gradient(0xFF3B4D69, 0xFF23324A);

    public static Brush Solid(uint argb)
    {
        var brush = new SolidColorBrush(ToColor(argb));
        brush.Freeze();
        return brush;
    }

    public static Brush Gradient(uint first, uint second)
    {
        var brush = new LinearGradientBrush(ToColor(first), ToColor(second), 105);
        brush.Freeze();
        return brush;
    }

    private static Color ToColor(uint value) => Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    public static ControlTemplate RoundedButton(double radius, Brush background, Brush hover)
    {
        var shell = new FrameworkElementFactory(typeof(Border)) { Name = "GlassButton" };
        shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        shell.SetValue(Border.BackgroundProperty, background);
        shell.SetValue(Border.BorderBrushProperty, Solid(0x4FFFFFFF));
        shell.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetBinding(FrameworkElement.MarginProperty, new Binding(nameof(Control.Padding)) { RelativeSource = RelativeSource.TemplatedParent });
        content.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        shell.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = shell };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "GlassButton"));
        template.Triggers.Add(over);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .42));
        template.Triggers.Add(disabled);
        return template;
    }

    public static void StyleMenu(ContextMenu menu)
    {
        menu.FontFamily = Typeface;
        menu.HasDropShadow = true;
        var glass = new FrameworkElementFactory(typeof(Border));
        glass.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
        glass.SetValue(Border.BackgroundProperty, Frost);
        glass.SetValue(Border.BorderBrushProperty, Rim);
        glass.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        glass.SetValue(Border.PaddingProperty, new Thickness(6));
        glass.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        menu.Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = glass };

        var row = new FrameworkElementFactory(typeof(Border)) { Name = "MenuRow" };
        row.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        row.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        row.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));
        var caption = new FrameworkElementFactory(typeof(ContentPresenter));
        caption.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        row.AppendChild(caption);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = row };
        var highlight = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        highlight.Setters.Add(new Setter(Border.BackgroundProperty, Solid(0x335988C6), "MenuRow"));
        template.Triggers.Add(highlight);
        var style = new Style(typeof(MenuItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        menu.ItemContainerStyle = style;
    }
}

using System.Windows;
using WpfControl = System.Windows.Controls.Control;

namespace LiKanhaiTools;

internal static class ThemeBrush
{
    public static void Bind(FrameworkElement element, DependencyProperty property, string resourceKey) =>
        element.SetResourceReference(property, resourceKey);

    public static void ApplyStyle(FrameworkElement element, string styleKey)
    {
        if (System.Windows.Application.Current?.TryFindResource(styleKey) is Style)
        {
            element.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        }
    }

    public static void ThemeWindow(Window window)
    {
        window.SetResourceReference(WpfControl.BackgroundProperty, "KanhaiCanvasBrush");
        window.SetResourceReference(WpfControl.ForegroundProperty, "KanhaiTextBrush");
    }

    public static void ThemeSurface(FrameworkElement element)
    {
        element.SetResourceReference(WpfControl.BackgroundProperty, "KanhaiCardBrush");
        element.SetResourceReference(WpfControl.ForegroundProperty, "KanhaiTextBrush");
    }
}

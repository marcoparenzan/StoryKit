using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using StoryPoint.UI;
using Windows.Graphics;

namespace StoryPoint.Desktop.Platforms;

/// <summary>
/// The title bar of the window is the one of the editor: the content of the window reaches its top edge, the system
/// draws only the minimize, maximize and close buttons over it, and the editor says which areas move the window.
/// </summary>
internal sealed class IntegratedTitleBar : IWindowFrame
{
    internal static Microsoft.UI.Xaml.Window? Current =>
        Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;

    /// <summary>Called when the window exists: removes the title bar of the system.</summary>
    public static void Attach(Microsoft.UI.Xaml.Window window)
    {
        window.ExtendsContentIntoTitleBar = true;
        var bar = window.AppWindow.TitleBar;
        bar.PreferredHeightOption = TitleBarHeightOption.Tall;
        // The buttons of the window, in white over the colour of the editor.
        bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(180, 255, 255, 255);
        bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(40, 255, 255, 255);
        bar.ButtonHoverForegroundColor = Microsoft.UI.Colors.White;
        bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(70, 255, 255, 255);
        bar.ButtonPressedForegroundColor = Microsoft.UI.Colors.White;
    }

    private bool bandRemoved;

    /// <summary>
    /// MAUI keeps a band above the page for a title of its own. It has no public way to turn it off, so its two
    /// elements are found by name: the band is hidden and the space left for it taken back, also when MAUI sets it again.
    /// </summary>
    private void RemoveBandOfMaui(Microsoft.UI.Xaml.Window window)
    {
        if (bandRemoved) return;
        if (Find(window.Content, "AppTitleBarContainer") is not { } band || Find(window.Content, "ContentGrid") is not { } content) return;
        bandRemoved = true;

        void Hide()
        {
            if (band.Visibility != Microsoft.UI.Xaml.Visibility.Collapsed) band.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }
        void Reclaim()
        {
            if (content.Margin.Top != 0) content.Margin = new Microsoft.UI.Xaml.Thickness(content.Margin.Left, 0, content.Margin.Right, content.Margin.Bottom);
        }
        band.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Hide());
        content.RegisterPropertyChangedCallback(FrameworkElement.MarginProperty, (_, _) => Reclaim());
        Hide();
        Reclaim();
    }

    private static FrameworkElement? Find(DependencyObject node, string name)
    {
        if (node is FrameworkElement element && element.Name == name) return element;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Find(VisualTreeHelper.GetChild(node, i), name) is { } found) return found;
        return null;
    }

    public double SetTitleBar(PageArea bar, IReadOnlyList<PageArea> controls)
    {
        if (Current is not { Content.XamlRoot: { } root } window) return 0;
        var scale = root.RasterizationScale;
        RemoveBandOfMaui(window);
        var input = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);

        // The page fills the window, so its units only need the scale of the screen.
        RectInt32 Pixels(PageArea a) => new(
            (int)Math.Round(a.X * scale), (int)Math.Round(a.Y * scale), (int)Math.Round(a.Width * scale), (int)Math.Round(a.Height * scale));

        input.SetRegionRects(NonClientRegionKind.Caption, [Pixels(bar)]);
        input.SetRegionRects(NonClientRegionKind.Passthrough, [.. controls.Select(Pixels)]);
        return window.AppWindow.TitleBar.RightInset / scale;
    }
}

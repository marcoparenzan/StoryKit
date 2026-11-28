using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.UI.Windowing;
using Microsoft.Web.WebView2.Core;

namespace StoryPoint.Desktop.Platforms;

/// <summary>What a browser does by itself and a web view leaves to the application.</summary>
internal static class WebViewFeatures
{
    public static void Attach(BlazorWebView view) => view.BlazorWebViewInitialized += (_, e) =>
    {
        var core = e.WebView.CoreWebView2;
        // The microphone is for the editor only, and is used when the user presses its button.
        core.PermissionRequested += (sender, request) =>
        {
            if (request.PermissionKind != CoreWebView2PermissionKind.Microphone || !SameOrigin(sender.Source, request.Uri)) return;
            request.State = CoreWebView2PermissionState.Allow;
            request.Handled = true;
        };
        // Full screen asked by the page, for the presentation, makes the window fill the screen.
        core.ContainsFullScreenElementChanged += (sender, _) =>
            (view.Window?.Handler?.PlatformView as Microsoft.UI.Xaml.Window)?.AppWindow.SetPresenter(
                sender.ContainsFullScreenElement ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
    };

    private static bool SameOrigin(string page, string asking) =>
        Uri.TryCreate(page, UriKind.Absolute, out var a) && Uri.TryCreate(asking, UriKind.Absolute, out var b)
        && a.Scheme == b.Scheme && a.Authority == b.Authority;
}

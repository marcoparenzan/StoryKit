using Microsoft.AspNetCore.Components.WebView.Maui;
using StoryPoint.Hosting;

namespace StoryPoint.Desktop;

/// <summary>The application: one window with the editor.</summary>
public sealed class DesktopApp(PageFiles files) : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage(files)) { Title = "StoryPoint", Width = 1500, Height = 950 };
}

/// <summary>The editor, shown by the web view of the system.</summary>
public sealed class MainPage : ContentPage
{
    public MainPage(PageFiles files)
    {
        WebView = new BlazorWebView { HostPage = "wwwroot/index.html" };
        WebView.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Main) });
        // Fonts and pictures of documents are made by the application: it answers for them instead of a web server.
        WebView.WebResourceRequested += (_, request) =>
        {
            if (files.Find(request.Uri.AbsolutePath.TrimStart('/')) is not { } file) return;
            var headers = new Dictionary<string, string> { ["Content-Type"] = file.MediaType, ["X-Content-Type-Options"] = "nosniff" };
            if (file.Sandboxed) headers["Content-Security-Policy"] = PageFiles.SandboxPolicy;
            request.SetResponse(200, "OK", headers, new MemoryStream(file.Content, writable: false));
            request.Handled = true;
        };
        Platforms.WebViewFeatures.Attach(WebView);
        Content = WebView;
    }

    public BlazorWebView WebView { get; }
}

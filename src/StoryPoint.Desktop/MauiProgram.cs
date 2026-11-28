using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using StoryPoint.Hosting;
using StoryPoint.UI;

namespace StoryPoint.Desktop;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<DesktopApp>();

        // Settings come from the user secrets of the server and from environment variables, never from the program folder.
        builder.Configuration.AddUserSecrets(typeof(MauiProgram).Assembly, optional: true).AddEnvironmentVariables();
        StoryPointHost.AddServiceSettings(builder.Configuration);

        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        builder.Services.AddStoryPoint(builder.Configuration);
        builder.Services.AddSingleton<PageFiles>();
        // The title bar of the editor is the title bar of the window.
        builder.Services.AddSingleton<IWindowFrame, Platforms.IntegratedTitleBar>();
        // Files are chosen with the dialogs of Windows.
        builder.Services.AddSingleton<IFileDialogs, Platforms.WindowsFileDialogs>();
        builder.ConfigureLifecycleEvents(events => events.AddWindows(windows => windows.OnWindowCreated(window =>
        {
            Platforms.IntegratedTitleBar.Attach(window);
            CloseGuard.Attach(window);
        })));

        var app = builder.Build();
        StoryPointHost.Describe(app.Services, builder.Configuration, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("StoryPoint"));
        return app;
    }
}

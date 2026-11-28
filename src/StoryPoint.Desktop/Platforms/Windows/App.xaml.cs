namespace StoryPoint.Desktop.WinUI;

/// <summary>The Windows entry point of the application.</summary>
public partial class App : MauiWinUIApplication
{
    public App()
    {
        // By default the web view keeps its data next to the program, which may not be writable.
        const string Variable = "WEBVIEW2_USER_DATA_FOLDER";
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            Environment.SetEnvironmentVariable(Variable, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoryPoint", "webview"));
        InitializeComponent();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

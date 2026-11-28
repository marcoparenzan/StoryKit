using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using StoryPoint.UI;

namespace StoryPoint.Desktop;

/// <summary>Asks before a window with unsaved changes is closed, as a browser does for a page.</summary>
internal static class CloseGuard
{
    public static void Attach(Microsoft.UI.Xaml.Window window)
    {
        var leaving = false;
        var asking = false;
        window.AppWindow.Closing += async (_, closing) =>
        {
            if (leaving) return;
            // The answer comes later, so closing is put off until then.
            closing.Cancel = true;
            if (asking) return;
            asking = true;
            try
            {
                var dirty = false;
                if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is MainPage page)
                    await page.WebView.TryDispatchAsync(services =>
                    {
                        var editor = services.GetRequiredService<EditorController>();
                        dirty = editor.Session.IsDirty;
                        if (dirty) editor.SaveRecoveryNow();
                    });
                if (dirty && !await Confirm(window)) return;
                leaving = true;
                window.Close();
            }
            finally
            {
                asking = false;
            }
        };
    }

    private static async Task<bool> Confirm(Microsoft.UI.Xaml.Window window)
    {
        var dialog = new ContentDialog
        {
            Title = "Unsaved changes",
            Content = "The document has changes that are not saved. A recovery copy will be offered the next time.",
            PrimaryButtonText = "Close anyway",
            CloseButtonText = "Keep editing",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = window.Content.XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}

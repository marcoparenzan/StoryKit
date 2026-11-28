using System.Runtime.InteropServices;
using Microsoft.Windows.Storage.Pickers;
using StoryPoint.Format;
using StoryPoint.UI;

namespace StoryPoint.Desktop.Platforms;

/// <summary>The open, save and folder dialogs of Windows, over the window of the application.</summary>
internal sealed class WindowsFileDialogs : IFileDialogs
{
    public Task<string?> SaveFile(string folder, string suggestedName, FileType type) => Show(async window =>
    {
        var picker = new FileSavePicker(window)
        {
            SuggestedFolder = folder,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
            DefaultFileExtension = type.Extension,
            ShowOverwritePrompt = true,
        };
        picker.FileTypeChoices.Add(type.Description, [type.Extension]);
        var path = (await picker.PickSaveFileAsync())?.Path;
        // The extension decides how a document is read back.
        return path is null || path.EndsWith(type.Extension, StringComparison.OrdinalIgnoreCase) ? path : path + type.Extension;
    });

    public Task<string?> OpenDocument(string folder) => Show(async window =>
    {
        var picker = new FileOpenPicker(window) { SuggestedFolder = folder };
        picker.FileTypeChoices.Add($"StoryPoint documents ({PackageStore.ZipExtension}, {StoryYaml.FileName})",
            [PackageStore.ZipExtension, Path.GetExtension(StoryYaml.FileName)]);
        return (await picker.PickSingleFileAsync())?.Path;
    });

    public Task<string?> Folder(string folder) => Show(async window =>
        (await new FolderPicker(window) { SuggestedFolder = folder }.PickSingleFolderAsync())?.Path);

    private static Task<string?> Show(Func<Microsoft.UI.WindowId, Task<string?>> dialog) =>
        MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var window = IntegratedTitleBar.Current ?? throw new IOException("There is no window to show the dialog over.");
            try { return await dialog(window.AppWindow.Id); }
            catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException)
            {
                throw new IOException("The file dialog of Windows could not be shown: " + e.Message, e);
            }
        });
}

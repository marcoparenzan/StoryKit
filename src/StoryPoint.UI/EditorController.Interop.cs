using StoryPoint.Application;
using StoryPoint.Format;

namespace StoryPoint.UI;

/// <summary>PowerPoint files. Importing makes a new document; exporting never changes the open one.</summary>
public sealed partial class EditorController
{
    public const int MaxPresentationBytes = 100 * 1024 * 1024;

    public bool CanConvert => converter is not null;

    /// <summary>The report of the last conversion.</summary>
    public IReadOnlyList<ConversionNote> ConversionNotes { get; private set; } = [];

    /// <summary>Replaces the open document with a new, unsaved one made from the file.</summary>
    public bool ImportPresentation(byte[] bytes, string fileName) => Converting(() =>
    {
        var result = converter!.Import(bytes, fileName);
        Load(DocumentSession.Recover(result.Package, null, PackageKind.Folder, null), null);
        ConversionNotes = result.Notes;
        Report($"Imported {fileName} as a new document. Save it to keep it.");
    });

    /// <summary>The file to give to the user, or null when it cannot be made.</summary>
    public byte[]? ExportPresentation(PresentationExportOptions options)
    {
        byte[]? bytes = null;
        Converting(() =>
        {
            var result = converter!.Export(Session.Story, Session.Content, options);
            (bytes, ConversionNotes) = (result.Bytes, result.Notes);
            Report($"Exported {result.Slides} slide(s) to PowerPoint.");
        });
        return bytes;
    }

    private bool Converting(Action action)
    {
        ConversionNotes = [];
        if (converter is null)
        {
            Report("PowerPoint conversion is not available.", error: true);
            return false;
        }
        try
        {
            action();
            Notify();
            return true;
        }
        catch (ConversionException e)
        {
            Report(e.Message, error: true);
            Notify();
            return false;
        }
    }
}

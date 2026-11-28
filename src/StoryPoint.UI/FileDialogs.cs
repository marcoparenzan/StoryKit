namespace StoryPoint.UI;

/// <summary>A kind of file to save, as a dialog names it. The extension starts with a dot.</summary>
public sealed record FileType(string Description, string Extension)
{
    public static FileType Document { get; } = new("StoryPoint document", Format.PackageStore.ZipExtension);
    public static FileType Pdf { get; } = new("PDF document", ".pdf");
    public static FileType PowerPoint { get; } = new("PowerPoint presentation", ".pptx");
}

/// <summary>
/// The dialogs of the system to choose where files are. A host that has them registers this; without it (a browser)
/// the editor lists the documents of the workspace and files are downloaded. Every method returns null when the person
/// gives up.
/// </summary>
/// <remarks>An <see cref="IOException"/> means the dialog could not be shown.</remarks>
public interface IFileDialogs
{
    /// <summary>Asks for a file to write. The dialog itself asks before an existing file is replaced.</summary>
    /// <param name="folder">Where the dialog starts.</param>
    Task<string?> SaveFile(string folder, string suggestedName, FileType type);

    /// <summary>Asks for a document: a <c>.storypoint</c> file, or the <c>story.yaml</c> of a folder document.</summary>
    Task<string?> OpenDocument(string folder);

    /// <summary>Asks for a folder to keep a document in.</summary>
    Task<string?> Folder(string folder);
}

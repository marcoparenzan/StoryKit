namespace StoryPoint.UI;

public static class FileNames
{
    /// <summary>A name for the exported file, from the title of the document.</summary>
    public static string Pdf(string title) => Of(title, FileType.Pdf);

    public static string Pptx(string title) => Of(title, FileType.PowerPoint);

    public static string Of(string title, FileType type) => Stem(title) + type.Extension;

    private static string Stem(string title)
    {
        var name = new string([.. title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-')]).Trim();
        return name.Length == 0 ? "story" : name[..Math.Min(name.Length, 80)];
    }
}

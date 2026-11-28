namespace StoryPoint.UI;

public static class FileNames
{
    /// <summary>A name for the exported file, from the title of the document.</summary>
    public static string Pdf(string title) => Stem(title) + ".pdf";

    public static string Pptx(string title) => Stem(title) + ".pptx";

    private static string Stem(string title)
    {
        var name = new string([.. title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-')]).Trim();
        return name.Length == 0 ? "story" : name[..Math.Min(name.Length, 80)];
    }
}

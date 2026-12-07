namespace StoryImages.UI;

public sealed partial class ImagesController
{
    /// <summary>The open project; null when the folder shown holds projects, not one.</summary>
    public StoryProject? Project
    {
        get
        {
            try
            {
                return StoryProject.Exists(Library.Root) ? StoryProject.Open(Library.Root) : null;
            }
            catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException)
            {
                (Message, MessageIsError) = (e.Message, true);
                return null;
            }
        }
    }

    /// <summary>The folder that holds the projects: never that of a project.</summary>
    public string Home { get; private set; } = HomeOf(library.Root);

    private static string HomeOf(string folder) => StoryProject.Exists(folder) ? Path.GetDirectoryName(folder) ?? folder : folder;

    public IReadOnlyList<string> Projects() => new ImageLibrary(Home).Projects();

    /// <summary>Opens a project; one that is not there is reported, and the projects are shown.</summary>
    public bool OpenProject(string folder)
    {
        if (!StoryProject.Exists(folder))
        {
            Report($"There is no project '{Path.GetFileName(folder)}' in {Path.GetDirectoryName(folder)}.", error: true);
            return false;
        }
        UseLibrary(folder);
        return true;
    }

    public bool NewProject(string name)
    {
        name = Names.Line(name);
        var folder = PackagePath.IsSafe(name) && !name.Contains('/') ? name : Names.Slug(name);
        if (folder.Length == 0)
        {
            Report("The project needs a name.", error: true);
            return false;
        }
        var path = Path.Combine(Home, folder);
        return Try(() =>
        {
            if (Path.Exists(path) && !StoryProject.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
                throw new IOException($"'{path}' is not an empty folder.");
            StoryProject.Open(path);
            UseLibrary(path);
        });
    }

    public void LeaveProject() => UseLibrary(Home);

    public bool ChangeProject(Func<StoryProject, StoryProject> change) => Project is not null && Try(() =>
    {
        StoryProject.Change(Library.Root, change);
        (Message, MessageIsError) = ("The project is saved.", false);
        Notify();
    });

    public bool AddStyleImage(string name, byte[] bytes) => Project is not null && Try(() =>
    {
        if (bytes.Length > SetSession.MaxFileBytes || Pixels.Size(bytes) is null)
            throw new IOException($"'{name}' is not a picture that can be read.");
        var folder = Path.Combine(Library.Root, StoryProject.Resources, StoryProject.StyleFolder);
        Directory.CreateDirectory(folder);
        var stem = Names.Slug(Path.GetFileNameWithoutExtension(name));
        if (stem.Length == 0) stem = "style";
        var extension = Path.GetExtension(name).ToLowerInvariant();
        var file = stem + extension;
        for (var n = 2; File.Exists(Path.Combine(folder, file)); n++) file = $"{stem}-{n}{extension}";
        File.WriteAllBytes(Path.Combine(folder, file), bytes);
        StoryProject.Change(Library.Root, p => p with { StyleImages = p.StyleImages.Add(file) });
        Notify();
    });

    public string StylePath(string file) => Path.Combine(Library.Root, StoryProject.Resources, StoryProject.StyleFolder, file);

    /// <summary>The open item as it is to be drawn now.</summary>
    private ImageSet Drawn(ImageSet set) => Project?.Apply(set) ?? set;

    // ───── sprite sheets ─────

    /// <summary>Sprite sheets of the open item, or of every item of the project.</summary>
    public void MakeSpriteSheets(bool all = false)
    {
        if (Project is not { } project) return;
        Try(() =>
        {
            var sheets = 0;
            var items = 0;
            var folders = all ? project.Items.Select(i => Library.FolderOf(i.Id)) : Session is { } open ? [open.Folder] : [];
            string? last = null;
            foreach (var folder in folders.ToList())
            {
                var written = SetSession.Open(folder).WriteSpriteSheets(project);
                if (written.Count == 0) continue;
                (sheets, items, last) = (sheets + written.Count, items + 1, Path.Combine(folder, "sheets"));
            }
            (Message, MessageIsError) = sheets == 0
                ? ("There is no approved picture yet.", true)
                : ($"{sheets} sprite sheet(s) for {items} item(s): {(items == 1 ? last : Path.Combine(Library.Root, StoryProject.Resources))}", false);
            Notify();
        });
    }
}

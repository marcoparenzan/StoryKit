namespace StoryImages;

/// <param name="Name">The id of the item; <paramref name="Title"/> is its name as written.</param>
public sealed record SetEntry(string Folder, string Name, int Pictures, ImmutableArray<string> Tags, string Title, string Parent)
{
    public string Id => Name;
}

/// <summary>The items of one project, each addressed by its folder under <c>resources/</c>.</summary>
public sealed class ImageLibrary
{
    public ImageLibrary(string root) => Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>The folder of the project, or of the projects when it holds no <c>project.yaml</c>.</summary>
    public string Root { get; }

    public string FolderOf(string id) => Path.Combine(Root, StoryProject.Resources, id);

    public IReadOnlyList<SetEntry> List() => !StoryProject.Exists(Root) ? [] :
    [
        .. StoryProject.Open(Root).Items.OrderBy(i => i.Id, StringComparer.OrdinalIgnoreCase).Select(i =>
            new SetEntry(FolderOf(i.Id), i.Id, i.Set.Pictures.Count(p => p.State == PictureState.Approved), i.Set.Tags, i.Set.Name, i.Set.Parent)),
    ];

    /// <summary>The items with those each one holds right after it, and how deep they are.</summary>
    public IReadOnlyList<(SetEntry Entry, int Depth)> Tree()
    {
        var entries = List();
        var ids = entries.Select(e => e.Id).ToHashSet();
        var placed = new HashSet<string>();
        var tree = new List<(SetEntry, int)>();
        void Place(SetEntry entry, int depth)
        {
            if (!placed.Add(entry.Id)) return;
            tree.Add((entry, depth));
            foreach (var child in entries.Where(e => e.Parent == entry.Id)) Place(child, depth + 1);
        }
        foreach (var entry in entries.Where(e => !ids.Contains(e.Parent))) Place(entry, 0);
        // Items that hold one another, which only a change by hand can cause, are still listed.
        foreach (var entry in entries) Place(entry, 0);
        return tree;
    }

    /// <summary>The projects found in the folders below this one.</summary>
    public IReadOnlyList<string> Projects() => !Directory.Exists(Root) ? [] :
        [.. Directory.EnumerateDirectories(Root).Where(StoryProject.Exists).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>A folder for a new item called so, not used yet.</summary>
    public string NewFolder(string name)
    {
        var slug = Names.Slug(name);
        if (slug.Length == 0) slug = "item";
        var used = StoryProject.Exists(Root) ? StoryProject.Open(Root).Items.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        used.Add(StoryProject.StyleFolder);
        var id = slug;
        for (var n = 2; used.Contains(id) || Path.Exists(FolderOf(id)); n++) id = $"{slug}-{n}";
        return FolderOf(id);
    }
}

public sealed class SetChangedException(string folder)
    : IOException($"'{Path.GetFileName(folder)}' was changed on disk after it was read here.");

/// <summary>
/// An open image set. Pictures are files of its folder; none is ever deleted: a picture that is rejected or replaced
/// is moved aside, under <c>.storyimages/</c>.
/// </summary>
public sealed class SetSession
{
    public const long MaxFileBytes = 20 * 1024 * 1024;
    private const string Aside = ".storyimages";
    private string? stored;

    private SetSession(string folder, ImageSet set, string? stored) => (Folder, Set, this.stored) = (folder, set, stored);

    public string Folder { get; }
    /// <summary>The name of the folder, which names the files of the poses.</summary>
    public string Slug => Path.GetFileName(Folder);
    public ImageSet Set { get; private set; }

    /// <summary>The folder of the project this item belongs to.</summary>
    public string Project => ProjectOf(Folder);

    private static string ProjectOf(string folder)
    {
        var resources = Path.GetDirectoryName(folder);
        return resources is not null && Path.GetFileName(resources) == StoryProject.Resources && Path.GetDirectoryName(resources) is { } project
            ? project
            : throw new DocumentFormatException($"'{folder}' is not an item of a project: it must be a folder under {StoryProject.Resources}.");
    }

    private static string ChatFile(string folder) => Path.Combine(ProjectOf(folder), "chat", Path.GetFileName(folder) + ".yaml");

    public static SetSession Create(string folder, ImageSet set)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var id = Path.GetFileName(folder);
        if (SetFormat.Check(set) is { } problem) throw new DocumentFormatException(problem);
        StoryProject.Change(ProjectOf(folder), project =>
        {
            if (project.Items.Any(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase))
                || (Path.Exists(folder) && (File.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any())))
                throw new IOException($"'{id}' is already in the project.");
            return project with { Items = project.Items.Add(new ProjectItem(id, set with { Chat = [] })) };
        });
        Directory.CreateDirectory(folder);
        WriteChat(folder, set.Chat);
        return Open(folder);
    }

    public static SetSession Open(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var project = ProjectOf(folder);
        if (!StoryProject.Exists(project)) throw new DocumentFormatException($"'{project}' has no {StoryProject.FileName}.");
        var set = Current(folder, StoryProject.Open(project))
            ?? throw new DocumentFormatException($"'{Path.GetFileName(folder)}' is not in the project.");
        return new SetSession(folder, set, SetFormat.Write(set));
    }

    private static ImageSet? Current(string folder, StoryProject project)
    {
        var item = project.Items.FirstOrDefault(i => i.Id == Path.GetFileName(folder));
        if (item is null) return null;
        var chat = ChatFile(folder);
        return item.Set with
        {
            Chat = File.Exists(chat) ? SetFormat.ReadChat(PackageFiles.Text(File.ReadAllBytes(chat), Path.GetFileName(chat))) : [],
        };
    }

    private static void WriteChat(string folder, ImmutableArray<ChatMessage> chat)
    {
        var file = ChatFile(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", SetFormat.WriteChat(chat));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    /// <summary>Writes the new value of the item, which becomes the current one.</summary>
    /// <exception cref="SetChangedException">This item was changed by something else since it was read.</exception>
    public void Save(ImageSet next)
    {
        if (SetFormat.Check(next) is { } problem) throw new DocumentFormatException(problem);
        StoryProject.Change(Project, project =>
        {
            // Other items of the same project may have changed meanwhile: only this one must be as it was read.
            if (Current(Folder, project) is not { } current || SetFormat.Write(current) != stored) throw new SetChangedException(Folder);
            WriteChat(Folder, next.Chat);
            var index = project.Items.Select((item, i) => (item, i)).First(x => x.item.Id == Slug).i;
            return project with { Items = project.Items.SetItem(index, new ProjectItem(Slug, next with { Chat = [] })) };
        });
        (Set, stored) = (next, SetFormat.Write(next));
    }

    /// <summary>The full path of a file of the item, or of a picture of the style of the project.</summary>
    public string PathOf(string file)
    {
        var (root, path) = file.StartsWith(StoryProject.StylePrefix, StringComparison.Ordinal)
            ? (Path.Combine(Project, StoryProject.Resources, StoryProject.StyleFolder), file[StoryProject.StylePrefix.Length..])
            : (Folder, file);
        return PackagePath.IsSafe(path)
            ? Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))
            : throw new IOException($"'{file}' is not a path inside the project.");
    }

    public byte[]? Content(string file)
    {
        var path = PathOf(file);
        return File.Exists(path) && new FileInfo(path).Length <= MaxFileBytes ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Writes a new file in a folder of the set, never over another, and returns its path inside the set.</summary>
    public string Put(string folder, string name, ReadOnlySpan<byte> bytes)
    {
        var extension = new string([.. Path.GetExtension(name).ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '.')]);
        var stem = Names.Slug(Path.GetFileNameWithoutExtension(name));
        if (stem.Length == 0) stem = "file";
        var file = $"{folder}/{stem}{extension}";
        for (var n = 2; File.Exists(PathOf(file)); n++) file = $"{folder}/{stem}-{n}{extension}";
        var path = PathOf(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.CreateNew);
        stream.Write(bytes);
        return file;
    }

    /// <summary>Moves a file of the set to another folder of it, under a name not used there, and returns the new path.</summary>
    private string Move(string file, string folder, string name)
    {
        var extension = Path.GetExtension(file);
        var target = $"{folder}/{name}{extension}";
        for (var n = 2; File.Exists(PathOf(target)); n++) target = $"{folder}/{name}-{n}{extension}";
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(target))!);
        File.Move(PathOf(file), PathOf(target));
        return target;
    }

    /// <summary>Keeps a picture just made, waiting to be looked at.</summary>
    public Picture AddCandidate(string pose, byte[] png, int width, int height, string prompt, string? model, DateTimeOffset now)
    {
        var file = Put($"{Aside}/candidates", $"{pose}.png", png);
        var picture = new Picture
        {
            Id = Names.NewId("p"), Pose = pose, File = file, Width = width, Height = height, Prompt = prompt, Model = model, Created = now,
        };
        Save(Set with
        {
            Pictures = Set.Pictures.Add(picture),
            Poses = Set.Poses.Contains(pose) ? Set.Poses : Set.Poses.Add(pose),
        });
        return picture;
    }

    /// <summary>
    /// Keeps a picture: it becomes <c>poses/&lt;item&gt;-&lt;pose&gt;.png</c>, or <c>…-2.png</c> when the pose has one
    /// already. A pose can have several pictures.
    /// </summary>
    public void Approve(string id)
    {
        var picture = Find(id);
        if (picture.State == PictureState.Approved) return;
        var file = Move(picture.File, "poses", $"{Slug}-{picture.Pose}");
        Save(Set with { Pictures = Set.Pictures.Replace(picture, picture with { State = PictureState.Approved, File = file }) });
    }

    /// <summary>
    /// Writes the sprite sheets of the kept pictures, in the order of the poses, as
    /// <c>sheets/&lt;item&gt;-NN.png</c>, with <c>sheets/&lt;item&gt;.yaml</c> saying which pose is in which cell. Earlier
    /// sheets are moved aside.
    /// </summary>
    public IReadOnlyList<string> WriteSpriteSheets(StoryProject project)
    {
        var kept = Set.Poses.SelectMany(pose => Set.Pictures.Where(p => p.Pose == pose && p.State == PictureState.Approved).OrderBy(p => p.Created))
            .Select(p => (p.Pose, p.File, Bytes: Content(p.File))).Where(p => p.Bytes is not null).ToList();
        if (kept.Count == 0) return [];
        var pages = Pixels.SpriteSheets([.. kept.Select(p => p.Bytes!)], project.SheetWidth, project.SheetHeight, project.CellWidth, project.CellHeight).ToList();
        var folder = PathOf("sheets");
        if (Directory.Exists(folder))
            foreach (var old in Directory.EnumerateFiles(folder).ToList())
                Move($"sheets/{Path.GetFileName(old)}", $"{Aside}/replaced/sheets", Path.GetFileNameWithoutExtension(old));
        var files = pages.Select((page, i) => Put("sheets", $"{Slug}-{i + 1:00}.png", page)).ToList();
        var (columns, rows) = (project.SheetWidth / project.CellWidth, project.SheetHeight / project.CellHeight);
        var index = YamlText.Write(new Map()
            .Add("size", new Inline([project.SheetWidth, project.SheetHeight]))
            .Add("cell", new Inline([project.CellWidth, project.CellHeight]))
            .Add("sprites", kept.Select((p, i) => (object)new Map()
                .Add("pose", p.Pose).Add("sheet", Path.GetFileName(files[i / (columns * rows)]))
                .Add("at", new Inline([i % columns * project.CellWidth, i / columns % rows * project.CellHeight]))
                .Add("source", p.File)).ToList()));
        Put("sheets", $"{Slug}.yaml", PackageFiles.Bytes(index));
        return files;
    }

    /// <summary>Puts a picture aside; it can be taken back.</summary>
    public void Reject(string id)
    {
        var picture = Find(id);
        if (picture.State == PictureState.Rejected) return;
        var file = Move(picture.File, $"{Aside}/rejected", picture.Pose);
        Save(Set with { Pictures = Set.Pictures.Replace(picture, picture with { State = PictureState.Rejected, File = file }) });
    }

    /// <summary>Makes a picture put aside a candidate again.</summary>
    public void Restore(string id)
    {
        var picture = Find(id);
        if (picture.State is PictureState.Candidate or PictureState.Approved) return;
        var file = Move(picture.File, $"{Aside}/candidates", picture.Pose);
        Save(Set with { Pictures = Set.Pictures.Replace(picture, picture with { State = PictureState.Candidate, File = file }) });
    }

    private Picture Find(string id) => Set.Pictures.FirstOrDefault(p => p.Id == id) ?? throw new IOException("The picture is not in the set.");
}

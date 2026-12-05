namespace StoryImages;

public sealed record SetEntry(string Folder, string Name, int Pictures, ImmutableArray<string> Tags);

/// <summary>A folder that holds image sets, one folder each.</summary>
public sealed class ImageLibrary
{
    public ImageLibrary(string root) => Root = Path.GetFullPath(root);

    public string Root { get; }

    public IReadOnlyList<SetEntry> List()
    {
        if (!Directory.Exists(Root)) return [];
        var found = new List<SetEntry>();
        foreach (var folder in Directory.EnumerateDirectories(Root).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(Path.Combine(folder, SetFormat.FileName))) continue;
            var poses = Path.Combine(folder, "poses");
            found.Add(new SetEntry(folder, Path.GetFileName(folder), Directory.Exists(poses) ? Directory.EnumerateFiles(poses, "*.png").Count() : 0, TagsOf(folder)));
        }
        return found;
    }

    /// <summary>A set that cannot be read is still listed, without tags: opening it says why.</summary>
    private static ImmutableArray<string> TagsOf(string folder)
    {
        try
        {
            return SetSession.Open(folder).Set.Tags;
        }
        catch (Exception e) when (e is DocumentFormatException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A folder for a new set called so, not used yet.</summary>
    public string NewFolder(string name)
    {
        var slug = Names.Slug(name);
        if (slug.Length == 0) slug = "set";
        var path = Path.Combine(Root, slug);
        for (var n = 2; Path.Exists(path); n++) path = Path.Combine(Root, $"{slug}-{n}");
        return path;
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

    public static SetSession Create(string folder, ImageSet set)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.Exists(folder) && (File.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any()))
            throw new IOException($"'{folder}' is not an empty folder.");
        Directory.CreateDirectory(folder);
        var session = new SetSession(folder, set, null);
        session.Save(set);
        return session;
    }

    public static SetSession Open(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var file = Path.Combine(folder, SetFormat.FileName);
        if (!File.Exists(file)) throw new DocumentFormatException($"'{folder}' has no {SetFormat.FileName}.");
        var fingerprint = Fingerprint(folder);
        var set = SetFormat.Read(PackageFiles.Text(File.ReadAllBytes(file), SetFormat.FileName));
        return new SetSession(folder, set, fingerprint);
    }

    private static string? Fingerprint(string folder) => PackageFiles.Fingerprint(folder, PackageKind.Folder, SetFormat.FileName);

    /// <summary>Writes the new value of the set, which becomes the current one.</summary>
    /// <exception cref="SetChangedException">The stored set was changed by something else.</exception>
    public void Save(ImageSet next)
    {
        if (Fingerprint(Folder) is { } current && current != stored) throw new SetChangedException(Folder);
        if (SetFormat.Check(next) is { } problem) throw new DocumentFormatException(problem);
        PackageFiles.Save(Folder, PackageKind.Folder, SetFormat.FileName, PackageFiles.Bytes(SetFormat.Write(next)), [], "StoryImages");
        (Set, stored) = (next, Fingerprint(Folder));
    }

    /// <summary>The full path of a file of the set.</summary>
    public string PathOf(string file) => PackagePath.IsSafe(file)
        ? Path.Combine(Folder, file.Replace('/', Path.DirectorySeparatorChar))
        : throw new IOException($"'{file}' is not a path inside the set.");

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
    /// Makes a picture the one of its pose: it becomes <c>poses/&lt;set&gt;-&lt;pose&gt;.png</c>. The one it replaces is
    /// moved aside.
    /// </summary>
    public void Approve(string id)
    {
        var picture = Find(id);
        if (picture.State == PictureState.Approved) return;
        var pictures = Set.Pictures;
        if (Set.Approved(picture.Pose) is { } old)
        {
            var kept = File.Exists(PathOf(old.File)) ? Move(old.File, $"{Aside}/replaced", $"{Slug}-{old.Pose}") : old.File;
            pictures = pictures.Replace(old, old with { State = PictureState.Replaced, File = kept });
        }
        var file = Move(picture.File, "poses", $"{Slug}-{picture.Pose}");
        Save(Set with { Pictures = pictures.Replace(picture, picture with { State = PictureState.Approved, File = file }) });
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

using System.Globalization;

namespace StoryWords;

/// <param name="Changes">What the assistant did to the tree while answering, in words.</param>
public sealed record Message(string Id, bool FromUser, DateTimeOffset At, string Text)
{
    public ImmutableArray<string> Files { get; init; } = [];
    public ImmutableArray<string> Changes { get; init; } = [];
}

public sealed class ProjectChangedException(string folder)
    : IOException($"'{Path.GetFileName(folder)}' was changed on disk after it was read here.");

/// <summary>
/// An open project: a folder with <c>words.yaml</c>, which describes every object, the conversation of each under
/// <c>chat/</c> and the attached files under <c>files/</c>.
/// </summary>
public sealed class WordsSession
{
    public const long MaxFileBytes = 20 * 1024 * 1024;
    /// <summary>The name of the conversation about the whole project, beside those of the objects.</summary>
    public const string ProjectChat = "_project";
    private string? stored;

    private WordsSession(string folder) => Folder = folder;

    public string Folder { get; }
    public WordsProject Project { get; private set; } = new();

    public static bool Exists(string folder) => File.Exists(Path.Combine(folder, WordsProject.FileName));

    private string? Fingerprint() => PackageFiles.Fingerprint(Folder, PackageKind.Folder, WordsProject.FileName);

    public static WordsSession Create(string folder, WordsProject project)
    {
        var session = new WordsSession(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        if (Path.Exists(session.Folder) && (File.Exists(session.Folder) || Directory.EnumerateFileSystemEntries(session.Folder).Any()))
            throw new IOException($"'{folder}' is not an empty folder.");
        Directory.CreateDirectory(session.Folder);
        session.Save(project);
        return session;
    }

    public static WordsSession Open(string folder)
    {
        var session = new WordsSession(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        if (!Exists(session.Folder)) throw new DocumentFormatException($"'{folder}' has no {WordsProject.FileName}.");
        session.stored = session.Fingerprint();
        session.Project = WordsProject.Read(
            PackageFiles.Text(File.ReadAllBytes(Path.Combine(session.Folder, WordsProject.FileName)), WordsProject.FileName));
        return session;
    }

    /// <exception cref="ProjectChangedException">The stored project was changed by something else.</exception>
    public void Save(WordsProject next)
    {
        if (Fingerprint() is { } current && current != stored) throw new ProjectChangedException(Folder);
        var text = WordsProject.Write(next);
        // Never write what could not be read back.
        WordsProject.Read(text);
        PackageFiles.Save(Folder, PackageKind.Folder, WordsProject.FileName, PackageFiles.Bytes(text), [], "StoryWords");
        (Project, stored) = (next, Fingerprint());
    }

    /// <summary>Keeps a copy of the project as it is now, before the assistant changes it.</summary>
    public void Remember(DateTimeOffset now)
    {
        var folder = Path.Combine(Folder, ".storywords", "history");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".yaml"),
            WordsProject.Write(Project));
    }

    private string ChatFile(string node) => PackagePath.IsSafe(node) && !node.Contains('/')
        ? Path.Combine(Folder, "chat", node + ".yaml")
        : throw new IOException($"'{node}' cannot name a conversation.");

    public ImmutableArray<Message> Chat(string node)
    {
        var file = ChatFile(node);
        if (!File.Exists(file)) return [];
        var m = new MapReader(YamlText.Parse(PackageFiles.Text(File.ReadAllBytes(file), Path.GetFileName(file))), "The chat");
        return
        [
            .. m.Items("chat").Select(item =>
            {
                var c = new MapReader(item, "A message");
                var message = new Message(c.String("id"), c.String("from") == "you",
                    DateTimeOffset.Parse(c.String("at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), c.String("text", ""))
                {
                    Files = [.. c.Items("files").Select(n => MapReader.Text(n, "file"))],
                    Changes = [.. c.Items("changes").Select(n => MapReader.Text(n, "change"))],
                };
                c.Done();
                return message;
            }),
        ];
    }

    public void Add(string node, Message message)
    {
        var file = ChatFile(node);
        var chat = Chat(node).Add(message);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", YamlText.Write(new Map().Add("chat", chat.Select(c => (object)new Map()
            .Add("id", c.Id).Add("from", c.FromUser ? "you" : "assistant").Add("at", c.At.ToString("O", CultureInfo.InvariantCulture))
            .Add("text", c.Text.Length == 0 ? null : c.Text)
            .Add("files", c.Files.Select(f => (object)f).ToList())
            .Add("changes", c.Changes.Select(f => (object)f).ToList())).ToList())));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    public byte[]? Content(string file)
    {
        if (!PackagePath.IsSafe(file)) return null;
        var path = Path.Combine(Folder, file.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) && new FileInfo(path).Length <= MaxFileBytes ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Writes an attached file, never over another, and returns its path inside the project.</summary>
    public string Put(string name, ReadOnlySpan<byte> bytes)
    {
        var extension = new string([.. Path.GetExtension(name).ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '.')]);
        var stem = new string([.. Path.GetFileNameWithoutExtension(name).Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(40)]);
        if (stem.Length == 0) stem = "file";
        var file = $"files/{stem}{extension}";
        for (var n = 2; File.Exists(Path.Combine(Folder, file)); n++) file = $"files/{stem}-{n}{extension}";
        Directory.CreateDirectory(Path.Combine(Folder, "files"));
        using var stream = new FileStream(Path.Combine(Folder, file), FileMode.CreateNew);
        stream.Write(bytes);
        return file;
    }
}

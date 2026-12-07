using System.Security.Cryptography;
using System.Text;
using StoryWords;

namespace StoryImages;

/// <param name="Group">The item that holds the scenes.</param>
/// <param name="Without">Who or what is in a scene but has no picture yet to show how it looks.</param>
public sealed record ScenesBrought(string Group, int Added, int Updated, ImmutableArray<string> Without);

/// <summary>
/// The scenes of a story as things to draw: one item for each, with the words of the scene and, as references, the
/// pictures of those who are in it. Its picture is an illustration of that moment, not of a single subject.
/// </summary>
public static class StoryScenes
{
    public const string Kind = "scena";
    /// <summary>The id of a scene item is this and the id of the scene in the story.</summary>
    public const string Prefix = "scene-";
    /// <summary>Where a scene item keeps the pictures of those who are in it; the file name says who.</summary>
    public const string CastFolder = "cast/";
    private const string GroupId = "story-scenes";
    private const int Width = 1536, Height = 1024;

    public static string ItemOf(string scene) => Prefix + Names.Slug(scene);

    /// <summary>The picture of a scene: the latest one made that was not rejected.</summary>
    public static Picture? Picture(ImageSet set) =>
        set.Pictures.Where(p => p.State is PictureState.Candidate or PictureState.Approved).OrderBy(p => p.Created).LastOrDefault();

    /// <summary>
    /// Makes an item for each scene of the story. Done again, it brings the words and the pictures of the cast up to
    /// date and leaves the pictures made and the conversations.
    /// </summary>
    public static ScenesBrought Bring(string folder, WordsProject words)
    {
        var scenes = SceneText.ScenesOf(words);
        if (scenes.Count == 0) throw new DocumentFormatException("The story has no scene.");
        var project = StoryProject.Open(folder);
        StoryProject.Keep(folder, "before-scenes");
        var library = new ImageLibrary(folder);

        SetSession Item(string id, ImageSet fresh)
        {
            if (project.Items.Any(i => i.Id == id)) return SetSession.Open(library.FolderOf(id));
            // Left by an item that was removed: its files are put aside, not lost.
            var left = library.FolderOf(id);
            if (Directory.Exists(left) && Directory.EnumerateFileSystemEntries(left).Any())
            {
                var aside = Path.Combine(folder, SetSession.Aside, "removed", $"{id}-{DateTime.Now:yyyyMMdd-HHmmss}");
                Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                Directory.Move(left, aside);
            }
            return SetSession.Create(left, fresh);
        }

        Item(GroupId, new ImageSet { Name = "Scene", Tags = [Kind], Width = Width, Height = Height });

        var without = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        var updated = 0;
        foreach (var scene in scenes)
        {
            var id = ItemOf(scene.Id);
            var name = Names.Line(scene.Title);
            var description = Names.Clean(scene.Text).Trim();
            var known = project.Items.Any(i => i.Id == id);
            var session = Item(id, new ImageSet
            {
                Name = name, Description = description, Parent = GroupId, Tags = [Kind], Width = Width, Height = Height,
            });

            var references = session.Set.References.Where(r => !r.File.StartsWith(CastFolder, StringComparison.Ordinal)).ToList();
            foreach (var member in Cast(project, SceneText.Read(scene.Text)))
            {
                var picture = member.Set.Pictures.LastOrDefault(p => p.State == PictureState.Approved)
                    ?? member.Set.Pictures.OrderBy(p => p.Created).LastOrDefault(p => p.State == PictureState.Candidate);
                var source = picture is null ? null : Path.Combine(library.FolderOf(member.Id), picture.File);
                if (source is null || !File.Exists(source))
                {
                    without.Add(member.Set.Name);
                    continue;
                }
                var bytes = File.ReadAllBytes(source);
                var file = $"{CastFolder}{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}/{member.Id}.png";
                var path = session.PathOf(file);
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                }
                references.Add(session.Set.References.FirstOrDefault(r => r.File == file)
                    ?? new Reference(Names.NewId("r"), file, ReferenceRole.Identity));
            }

            var next = session.Set with { Name = name, Description = description, References = [.. references] };
            var changed = next.Name != session.Set.Name || next.Description != session.Set.Description
                || !next.References.SequenceEqual(session.Set.References);
            if (changed) session.Save(next);
            if (!known) added++;
            else if (changed) updated++;
        }
        return new ScenesBrought(GroupId, added, updated, [.. without]);
    }

    // The characters named as present and the objects named as needed; a group stands for those it holds.
    private static IEnumerable<ProjectItem> Cast(StoryProject project, SceneText text)
    {
        // What is said to be part of the background, or not needed, is left to the words.
        var objects = string.Join(';', text.Objects.Split(';').Where(part =>
            !part.Contains("sfondo", StringComparison.OrdinalIgnoreCase) && !part.Contains("nessun", StringComparison.OrdinalIgnoreCase)));

        IEnumerable<ProjectItem> Named(string kind, string words) => project.Items
            .Where(i => i.Set.Tags.Contains(kind) && i.Set.Name.Length > 1 && words.Contains(i.Set.Name, StringComparison.OrdinalIgnoreCase));

        IEnumerable<ProjectItem> Members(ProjectItem item, int depth)
        {
            var held = project.Items.Where(i => i.Set.Parent == item.Id).ToList();
            return held.Count == 0 || depth > 16 ? [item] : held.SelectMany(i => Members(i, depth + 1));
        }

        return Named("personaggio", text.Present).Concat(Named("oggetto", objects))
            .SelectMany(i => Members(i, 0)).DistinctBy(i => i.Id);
    }

    /// <summary>The words sent to the image model for the illustration of a scene.</summary>
    public static string Prompt(ImageSet set, PictureRequest request, IReadOnlyList<(string Name, ReferenceRole? Role)> references)
    {
        var text = new StringBuilder(
            "Draw one illustration that tells this moment of a story, so that whoever sees it understands what the words say.");
        text.Append("\nMoment: ").Append(set.Name);
        if (set.Description.Length > 0) text.Append('\n').Append(set.Description);
        if (request.Description.Length > 0) text.Append("\nAsked for this picture: ").Append(request.Description);
        if (set.Style.Length > 0) text.Append("\nDrawing style: ").Append(set.Style);
        // Rules headed by another kind of picture, such as "Personaggi e oggetti: on a plain background", are not for scenes.
        var rules = string.Join('\n', set.Rules.Split('\n').Where(line => !ForOtherPictures(line)));
        if (rules.Trim().Length > 0) text.Append("\nAlways: ").Append(rules);
        for (var i = 0; i < references.Count; i++)
        {
            var (file, role) = references[i];
            text.Append("\nReference picture ").Append(i + 1).Append(": ");
            if (file.StartsWith(CastFolder, StringComparison.Ordinal))
                text.Append(Called(file)).Append(". Keep exactly the same face, hair, build and clothes; pose, expression, ")
                    .Append("size and angle come from the scene, not from this picture.");
            else if (role == ReferenceRole.Style)
                text.Append("ONLY the drawing technique: lines, shading, colours. Do not copy who or what is drawn in it.");
            else text.Append("attached by the person for this scene.");
        }
        if (references.Any(r => r.Name.StartsWith(CastFolder, StringComparison.Ordinal)))
            text.Append("\nEach of them appears at most once. Anyone else in the scene looks clearly different from all of them.");
        text.Append("\nShow the action as it happens, in the place described, with people reacting and looking at one another. ")
            .Append("Choose framing and light as the words suggest; where they ask for several shots, draw the single most telling one.")
            .Append("\nOne picture filling the whole frame: no panels, borders or frames. No written words, captions or speech ")
            .Append("bubbles: the words of the story are laid over the bottom later, so keep faces out of the lowest third and away ")
            .Append("from the top edge. The place is drawn all the way to the edges, never a blank background.");
        return text.ToString();
    }

    private static bool ForOtherPictures(string rule)
    {
        var colon = rule.IndexOf(':');
        if (colon <= 0) return false;
        var head = rule[..colon].ToLowerInvariant();
        return new[] { "personagg", "oggett", "fondal", "character", "object", "background" }.Any(head.Contains);
    }

    private static string Called(string file) => string.Join(' ',
        Path.GetFileNameWithoutExtension(file).Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}

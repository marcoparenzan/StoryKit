using System.Collections.Immutable;
using System.Text.RegularExpressions;
using StoryImages;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.Stories;

/// <summary>One thing of a StoryImages project with the picture that would be used for it.</summary>
/// <param name="File">The full path of the approved picture, or of the latest candidate; null when there is none.</param>
public sealed record Drawing(string Id, string Name, string Kind, string Parent, string Description, string? File, bool Approved);

/// <summary>What is proposed, or chosen, for one slide.</summary>
public sealed record SlidePictures(string SlideId, string Title, string? Background, ImmutableArray<string> Figures);

/// <param name="Placed">Pictures put on slides or replaced.</param>
/// <param name="Missing">Names that were chosen but have no picture yet.</param>
public sealed record Filled(int Placed, int Slides, ImmutableArray<string> Missing);

/// <summary>
/// Fills slides with the pictures of a project: the background of the scene behind everything, and who and what is in
/// it in front. The pictures put here are marked, so that filling again replaces only them and keeps their places.
/// </summary>
public static partial class FromImages
{
    private const string Mark = "storyimages";
    private const string ItemTag = "item:";

    /// <summary>Reads a project; nothing in it is changed.</summary>
    public static IReadOnlyList<Drawing> Read(string folder)
    {
        var file = Path.Combine(folder, StoryImages.StoryProject.FileName);
        var project = StoryImages.StoryProject.Read(File.ReadAllText(file));
        return
        [
            .. project.Items.Select(item =>
            {
                var picture = item.Set.Pictures.LastOrDefault(p => p.State == PictureState.Approved)
                    ?? item.Set.Pictures.OrderBy(p => p.Created).LastOrDefault(p => p.State == PictureState.Candidate);
                var path = picture is null ? null : Path.Combine(folder, StoryImages.StoryProject.Resources, item.Id, picture.File);
                if (path is not null && !File.Exists(path)) path = null;
                var kind = item.Set.Tags.FirstOrDefault(t => t is "personaggio" or "sfondo" or "oggetto") ?? "";
                return new Drawing(item.Id, item.Set.Name, kind, item.Set.Parent, item.Set.Description, path,
                    path is not null && picture!.State == PictureState.Approved);
            }),
        ];
    }

    private static bool Holds(IReadOnlyList<Drawing> all, Drawing item) => all.Any(d => d.Parent == item.Id);

    // What stands for an item: itself, or what it holds when it is a group.
    private static IEnumerable<Drawing> Members(IReadOnlyList<Drawing> all, Drawing item, int depth = 0) =>
        !Holds(all, item) || depth > 16 ? [item] : all.Where(d => d.Parent == item.Id).SelectMany(d => Members(all, d, depth + 1));

    private static bool Named(string text, Drawing item) => item.Name.Length > 1 && text.Contains(item.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The scene numbers a background says it is for, as in "Uso: scene 01–03 e la scena 07".</summary>
    private static HashSet<int> ScenesOf(string description)
    {
        var numbers = new HashSet<int>();
        var line = description.Split('\n').FirstOrDefault(l => l.Contains("scen", StringComparison.OrdinalIgnoreCase));
        if (line is null) return numbers;
        foreach (Match found in Ranges().Matches(line[line.IndexOf("scen", StringComparison.OrdinalIgnoreCase)..]))
        {
            var from = int.Parse(found.Groups[1].Value);
            var to = found.Groups[2].Success ? int.Parse(found.Groups[2].Value) : from;
            for (var n = from; n <= to && n - from < 100; n++) numbers.Add(n);
        }
        return numbers;
    }

    private static Drawing? Background(IReadOnlyList<Drawing> all, string title, string setting)
    {
        var backgrounds = all.Where(d => d.Kind == "sfondo" && !Holds(all, d)).ToList();
        if (SceneText.Number(title) is { } number)
        {
            var best = backgrounds.Select(d => (Drawing: d, Scenes: ScenesOf(d.Description))).Where(b => b.Scenes.Contains(number))
                // First those of a world the scene names, then the most particular one.
                .OrderByDescending(b => all.FirstOrDefault(d => d.Id == b.Drawing.Parent) is { } world && Named(setting, world))
                .ThenBy(b => b.Scenes.Count).Select(b => b.Drawing).FirstOrDefault();
            if (best is not null) return best;
        }
        return backgrounds.FirstOrDefault(d => Named(setting, d))
            ?? all.Where(d => d.Kind == "sfondo" && Named(setting, d)).SelectMany(d => Members(all, d)).FirstOrDefault();
    }

    /// <summary>For each slide that says where it happens or who is there, what the project has for it.</summary>
    public static IReadOnlyList<SlidePictures> Propose(StoryPoint.Model.Story story, IReadOnlyList<Drawing> all)
    {
        var proposals = new List<SlidePictures>();
        foreach (var slide in story.Slides)
        {
            var text = SceneText.Read(slide.Description?.PlainText ?? "");
            if (text.Setting.Length == 0 && text.Present.Length == 0 && text.Objects.Length == 0) continue;
            // What is said to be part of the background, or not needed, is not drawn on its own.
            var objects = string.Join(';', text.Objects.Split(';').Where(part =>
                !part.Contains("sfondo", StringComparison.OrdinalIgnoreCase) && !part.Contains("nessun", StringComparison.OrdinalIgnoreCase)));
            var figures = all.Where(d => d.Kind == "personaggio" && Named(text.Present, d))
                .Concat(all.Where(d => d.Kind == "oggetto" && Named(objects, d)))
                .SelectMany(d => Members(all, d)).Select(d => d.Id).Distinct();
            proposals.Add(new SlidePictures(slide.Id, slide.Title, Background(all, slide.Title, text.Setting)?.Id, [.. figures]));
        }
        return proposals;
    }

    private static string? ItemOf(VisualObject o) => o.Semantics?.Tags.Contains(Mark) == true
        ? o.Semantics.Tags.FirstOrDefault(t => t.StartsWith(ItemTag, StringComparison.Ordinal))?[ItemTag.Length..]
        : null;

    private sealed record Piece(Drawing Drawing, byte[] Bytes, double Aspect);

    public static (CommandBatch Batch, Filled Result) Fill(DocumentSession session, IReadOnlyList<Drawing> all, IReadOnlyList<SlidePictures> chosen)
    {
        var story = session.Story;
        var resources = new Dictionary<string, Resource>();
        var added = new List<ICommand>();
        var prepared = new Dictionary<(string, bool, int), Piece?>();
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var slides = new Dictionary<string, ImmutableArray<VisualObject>>();
        var placed = 0;

        Resource Import(Piece piece)
        {
            var resource = session.Import(piece.Bytes, piece.Drawing.Id + ".png", ResourceKind.Image, "image/png");
            if (resources.TryGetValue(resource.Sha256, out var known)) return known;
            resources.Add(resource.Sha256, resource);
            if (session.Story.Resources.All(r => r.Id != resource.Id)) added.Add(new AddResource(resource));
            return resource;
        }

        Piece? Prepare(Drawing drawing, StoryPoint.Model.Size size, bool background)
        {
            var key = (drawing.Id, background, (int)(size.Width / size.Height * 1000));
            if (prepared.TryGetValue(key, out var done)) return done;
            Piece? piece = null;
            if (drawing.File is { } file)
            {
                var bytes = File.ReadAllBytes(file);
                var made = background ? Pixels.Cover(bytes, size.Width / size.Height) : Pixels.CutOut(bytes);
                if (made is not null && Pixels.Size(made) is var (w, h)) piece = new Piece(drawing, made, (double)w / h);
            }
            return prepared[key] = piece;
        }

        foreach (var choice in chosen)
        {
            if (story.FindSlide(choice.SlideId) is not { } slide) continue;
            var size = slide.Size;
            var objects = slide.Objects.ToList();
            var wanted = new List<(Drawing Drawing, bool Back)>();
            if (all.FirstOrDefault(d => d.Id == choice.Background) is { } back) wanted.Add((back, true));
            wanted.AddRange(choice.Figures.Select(id => all.FirstOrDefault(d => d.Id == id)).OfType<Drawing>().Select(d => (d, false)));

            // What is no longer chosen goes; what is chosen but has no picture yet stays as it is.
            objects.RemoveAll(o => ItemOf(o) is { } item && wanted.All(w => w.Drawing.Id != item));

            var fresh = new List<(Piece Piece, double Height)>();
            foreach (var (drawing, isBack) in wanted)
            {
                if (Prepare(drawing, size, isBack) is not { } piece)
                {
                    missing.Add(drawing.Name);
                    continue;
                }
                var resource = Import(piece);
                var index = objects.FindIndex(o => ItemOf(o) == drawing.Id);
                if (index >= 0 && objects[index] is ImageObject old)
                {
                    // The same place and height, standing on the same line.
                    var width = isBack ? old.Frame.Width : old.Frame.Height * piece.Aspect;
                    var frame = old.Frame with { X = old.Frame.X + (old.Frame.Width - width) / 2, Width = width };
                    objects[index] = old with { Resource = resource.Id, Frame = frame };
                    placed++;
                }
                else if (isBack)
                {
                    objects.Insert(0, Picture(slide.Id, drawing, resource, new Rect(0, 0, size.Width, size.Height)));
                    placed++;
                }
                else fresh.Add((piece, size.Height * (drawing.Kind == "oggetto" ? 0.34 : 0.62)));
            }

            if (fresh.Count > 0)
            {
                // New figures stand in a row above the sentence for the audience, smaller when they are many.
                var gap = size.Width * 0.02;
                var total = fresh.Sum(f => f.Height * f.Piece.Aspect) + gap * (fresh.Count - 1);
                var scale = Math.Min(1, size.Width * 0.94 / total);
                var x = (size.Width - total * scale) / 2;
                var bottom = size.Height * 0.79;
                // In front of the other pictures and behind the words.
                var at = objects.FindIndex(o => o is TextObject);
                if (at < 0) at = objects.Count;
                foreach (var (piece, height) in fresh)
                {
                    var (w, h) = (height * piece.Aspect * scale, height * scale);
                    objects.Insert(at++, Picture(slide.Id, piece.Drawing, Import(piece), new Rect(x, bottom - h, w, h)));
                    x += w + gap * scale;
                    placed++;
                }
            }
            slides[slide.Id] = [.. objects];
        }

        var rewrite = new Rewrite(current => slides.Aggregate(current, (s, each) => s.ReplaceSlide(each.Key, slide => slide with
        {
            Objects = each.Value,
            // Animations of what is no longer there would not be valid.
            Timeline = Without(slide.Timeline, each.Value),
        })));
        return (new CommandBatch("Pictures from StoryImages", [.. added, rewrite]), new Filled(placed, slides.Count, [.. missing]));
    }

    private static ImmutableArray<AnimationSequence> Without(ImmutableArray<AnimationSequence> timeline, ImmutableArray<VisualObject> objects)
    {
        var there = objects.Flatten().Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. timeline.Select(sequence => sequence with
            {
                Steps = [.. sequence.Steps.Select(step => step with { Animations = step.Animations.RemoveAll(a => !there.Contains(a.Target)) })
                    .Where(step => !step.Animations.IsEmpty)],
            }).Where(sequence => !sequence.Steps.IsEmpty),
        ];
    }

    private static ImageObject Picture(string slide, Drawing drawing, Resource resource, Rect frame) => new()
    {
        Id = $"img-{StoryPoint.Model.Ids.New("p")}",
        Name = drawing.Name,
        Resource = resource.Id,
        Frame = frame,
        Semantics = new Semantics { Tags = [Mark, ItemTag + drawing.Id] },
    };

    [GeneratedRegex(@"\b(\d{1,2})\b(?:\s*[–—-]\s*(\d{1,2})\b)?")]
    private static partial Regex Ranges();
}

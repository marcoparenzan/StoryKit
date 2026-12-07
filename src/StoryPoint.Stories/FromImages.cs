using System.Collections.Immutable;
using StoryImages;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.Stories;

/// <summary>The illustration a StoryImages project has for one scene.</summary>
/// <param name="File">The full path of the approved picture, or of the latest candidate; null when there is none.</param>
public sealed record Drawing(string Id, string Name, string? File, bool Approved);

/// <summary>The slide of a scene and its illustration.</summary>
public sealed record SlidePicture(string SlideId, string Title, Drawing Scene);

/// <param name="Placed">Pictures put on slides or replaced.</param>
/// <param name="Missing">Scenes that are not drawn yet.</param>
public sealed record Filled(int Placed, ImmutableArray<string> Missing);

/// <summary>
/// Gives each slide of a scene its illustration, over the whole slide and behind the words. The pictures put here are
/// marked, so that filling again replaces only them and keeps their places.
/// </summary>
public static class FromImages
{
    private const string Mark = "storyimages";
    private const string ItemTag = "item:";
    private const string SlidePrefix = "words-";

    /// <summary>Reads the scenes of a project; nothing in it is changed.</summary>
    public static IReadOnlyList<Drawing> Read(string folder)
    {
        var file = Path.Combine(folder, StoryImages.StoryProject.FileName);
        var project = StoryImages.StoryProject.Read(File.ReadAllText(file));
        return
        [
            .. project.Items.Where(i => i.Id.StartsWith(StoryScenes.Prefix, StringComparison.Ordinal)).Select(item =>
            {
                var picture = StoryScenes.Picture(item.Set);
                var path = picture is null ? null : Path.Combine(folder, StoryImages.StoryProject.Resources, item.Id, picture.File);
                if (path is not null && !File.Exists(path)) path = null;
                return new Drawing(item.Id, item.Set.Name, path, path is not null && picture!.State == PictureState.Approved);
            }),
        ];
    }

    /// <summary>The slides that have a scene in the project.</summary>
    public static IReadOnlyList<SlidePicture> Match(StoryPoint.Model.Story story, IReadOnlyList<Drawing> all) =>
    [
        .. from slide in story.Slides
           where slide.Id.StartsWith(SlidePrefix, StringComparison.Ordinal)
           let scene = all.FirstOrDefault(d => d.Id == StoryScenes.ItemOf(slide.Id[SlidePrefix.Length..]))
           where scene is not null
           select new SlidePicture(slide.Id, slide.Title, scene),
    ];

    private static string? ItemOf(VisualObject o) => o.Semantics?.Tags.Contains(Mark) == true
        ? o.Semantics.Tags.FirstOrDefault(t => t.StartsWith(ItemTag, StringComparison.Ordinal))?[ItemTag.Length..]
        : null;

    public static (CommandBatch Batch, Filled Result) Fill(DocumentSession session, IReadOnlyList<SlidePicture> chosen)
    {
        var resources = new Dictionary<string, Resource>();
        var added = new List<ICommand>();
        var missing = new List<string>();
        var slides = new Dictionary<string, ImmutableArray<VisualObject>>();
        var placed = 0;

        foreach (var (slideId, title, scene) in chosen)
        {
            if (session.Story.FindSlide(slideId) is not { } slide) continue;
            var size = slide.Size;
            // A scene not drawn yet leaves its slide as it is.
            if (scene.File is null || Pixels.Cover(File.ReadAllBytes(scene.File), size.Width / size.Height) is not { } bytes)
            {
                missing.Add(title);
                continue;
            }
            var resource = session.Import(bytes, scene.Id + ".png", ResourceKind.Image, "image/png");
            if (!resources.TryAdd(resource.Sha256, resource)) resource = resources[resource.Sha256];
            else if (session.Story.Resources.All(r => r.Id != resource.Id)) added.Add(new AddResource(resource));

            var objects = slide.Objects.ToList();
            objects.RemoveAll(o => ItemOf(o) is { } item && item != scene.Id);
            var index = objects.FindIndex(o => ItemOf(o) == scene.Id);
            if (index >= 0 && objects[index] is ImageObject old) objects[index] = old with { Resource = resource.Id };
            else
                objects.Insert(0, new ImageObject
                {
                    Id = $"img-{StoryPoint.Model.Ids.New("p")}",
                    Name = scene.Name,
                    Resource = resource.Id,
                    Frame = new Rect(0, 0, size.Width, size.Height),
                    Semantics = new Semantics { Tags = [Mark, ItemTag + scene.Id] },
                });
            slides[slide.Id] = [.. objects];
            placed++;
        }

        var rewrite = new Rewrite(current => slides.Aggregate(current, (s, each) => s.ReplaceSlide(each.Key, slide => slide with
        {
            Objects = each.Value,
            // Animations of what is no longer there would not be valid.
            Timeline = Without(slide.Timeline, each.Value),
        })));
        return (new CommandBatch("Pictures from StoryImages", [.. added, rewrite]), new Filled(placed, [.. missing]));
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
}

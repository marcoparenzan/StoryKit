using System.Collections.Immutable;
using System.Text;
using StoryImages;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryWords;

namespace StoryPoint.Stories;

/// <summary>A character or an object of a StoryImages project.</summary>
/// <param name="File">The full path of its approved picture, or of the latest candidate; null when there is none.</param>
public sealed record Asset(string Id, string Name, string Kind, string Parent, string? File);

/// <summary>What a StoryImages project gives to a drawing: its style and its characters and objects. Only read.</summary>
public sealed record AssetProject(string Folder, StoryImages.StoryProject Project, IReadOnlyList<Asset> Assets)
{
    public string Name => Path.GetFileName(Folder);

    public static AssetProject Read(string folder)
    {
        var project = StoryImages.StoryProject.Read(System.IO.File.ReadAllText(Path.Combine(folder, StoryImages.StoryProject.FileName)));
        var assets = project.Items.Select(item =>
        {
            var picture = item.Set.Pictures.LastOrDefault(p => p.State == PictureState.Approved)
                ?? item.Set.Pictures.OrderBy(p => p.Created).LastOrDefault(p => p.State == PictureState.Candidate);
            var path = picture is null ? null : Path.Combine(folder, StoryImages.StoryProject.Resources, item.Id, picture.File);
            var kind = item.Set.Tags.FirstOrDefault(t => t is "personaggio" or "oggetto") ?? "";
            return new Asset(item.Id, item.Set.Name, kind, item.Set.Parent, path is not null && System.IO.File.Exists(path) ? path : null);
        }).ToList();
        return new AssetProject(folder, project, assets);
    }
}

/// <summary>Everything that would be sent to draw the scene of one slide.</summary>
/// <param name="Cast">Who and what is in it, with a picture to show how they look.</param>
/// <param name="Without">Those who are in it and have no picture.</param>
public sealed record ScenePlan(string SlideId, string Title, string Prompt, ImmutableArray<string> References,
    ImmutableArray<string> Cast, ImmutableArray<string> Without);

/// <summary>
/// The picture of the scene a slide tells: made from the words of the slide, with the characters and objects of an
/// asset project as references, and kept in the presentation, over the whole slide and behind the words.
/// </summary>
public static class SceneDrawing
{
    public const string PictureTag = "scene-picture";
    private const string AssetsTag = "assets:";
    private const string SlidePrefix = "words-";
    private const int MaxReferences = 8;

    /// <summary>The slides that tell a scene of a story.</summary>
    public static IEnumerable<Slide> Scenes(StoryPoint.Model.Story story) => story.Slides.Where(s =>
        s.Id.StartsWith(SlidePrefix, StringComparison.Ordinal) && s.Id is not (SlidePrefix + "title" or SlidePrefix + "end"));

    public static ImageObject? PictureOf(Slide slide) =>
        slide.Objects.OfType<ImageObject>().FirstOrDefault(o => o.Semantics?.Tags.Contains(PictureTag) == true);

    /// <summary>The asset project the pictures of the document were drawn with; null before the first.</summary>
    public static string? AssetsUsed(StoryPoint.Model.Story story) => story.Slides.Select(PictureOf)
        .SelectMany(p => p?.Semantics?.Tags ?? []).FirstOrDefault(t => t.StartsWith(AssetsTag, StringComparison.Ordinal))?[AssetsTag.Length..];

    // The characters named as present and the objects named as needed; a group stands for those it holds.
    private static List<Asset> Cast(AssetProject assets, SceneText text)
    {
        // What is said to be part of the background, or not needed, is left to the words.
        var objects = string.Join(';', text.Objects.Split(';').Where(part =>
            !part.Contains("sfondo", StringComparison.OrdinalIgnoreCase) && !part.Contains("nessun", StringComparison.OrdinalIgnoreCase)));

        IEnumerable<Asset> Named(string kind, string words) => assets.Assets
            .Where(a => a.Kind == kind && a.Name.Length > 1 && words.Contains(a.Name, StringComparison.OrdinalIgnoreCase));

        IEnumerable<Asset> Members(Asset asset, int depth)
        {
            var held = assets.Assets.Where(a => a.Parent == asset.Id).ToList();
            return held.Count == 0 || depth > 16 ? [asset] : held.SelectMany(a => Members(a, depth + 1));
        }

        return Named("personaggio", text.Present).Concat(Named("oggetto", objects))
            .SelectMany(a => Members(a, 0)).DistinctBy(a => a.Id).ToList();
    }

    // Rules headed by another kind of picture, such as "Personaggi e oggetti: on a plain background", are not for scenes.
    private static bool ForOtherPictures(string rule)
    {
        var colon = rule.IndexOf(':');
        if (colon <= 0) return false;
        var head = rule[..colon].ToLowerInvariant();
        return new[] { "personagg", "oggett", "fondal", "character", "object", "background" }.Any(head.Contains);
    }

    /// <param name="wanted">What should be different, or must be in the picture; may be empty.</param>
    public static ScenePlan Plan(Slide slide, AssetProject assets, string wanted = "")
    {
        var description = slide.Description?.PlainText ?? "";
        var cast = Cast(assets, SceneText.Read(description));
        var shown = cast.Where(a => a.File is not null).Take(MaxReferences).ToList();
        var style = assets.Project.StyleImages
            .Select(f => Path.Combine(assets.Folder, StoryImages.StoryProject.Resources, StoryImages.StoryProject.StyleFolder, f))
            .Where(System.IO.File.Exists).Take(MaxReferences - shown.Count).ToList();

        var text = new StringBuilder(
            "Draw one illustration that tells this moment of a story, so that whoever sees it understands what the words say.");
        text.Append("\nMoment: ").Append(slide.Title);
        if (description.Length > 0) text.Append('\n').Append(description);
        if (slide.Notes?.PlainText is { Length: > 0 } action) text.Append("\nWhat happens: ").Append(action);
        var words = string.Join(' ', slide.Objects.Flatten().OfType<TextObject>().Select(t => t.Body.PlainText));
        if (words.Length > 0) text.Append("\nThe words the audience reads beside the picture: ").Append(words);
        if (wanted.Trim().Length > 0) text.Append("\nAsked for this picture: ").Append(wanted.Trim());
        if (assets.Project.Style.Length > 0) text.Append("\nDrawing style: ").Append(assets.Project.Style);
        var rules = string.Join('\n', assets.Project.Rules.Split('\n').Where(line => !ForOtherPictures(line))).Trim();
        if (rules.Length > 0) text.Append("\nAlways: ").Append(rules);
        for (var i = 0; i < shown.Count; i++)
            text.Append("\nReference picture ").Append(i + 1).Append(": ").Append(shown[i].Name)
                .Append(". Keep exactly the same face, hair, build and clothes; pose, expression, size and angle come from the scene, ")
                .Append("not from this picture.");
        for (var i = 0; i < style.Count; i++)
            text.Append("\nReference picture ").Append(shown.Count + i + 1)
                .Append(": ONLY the drawing technique: lines, shading, colours. Do not copy who or what is drawn in it.");
        // Without a count the model gives the face of a character to the unnamed people of the scene too.
        var people = shown.Where(a => a.Kind == "personaggio").Select(a => a.Name).ToList();
        if (people.Count > 0)
            text.Append("\nIn the whole picture there is exactly ").AppendJoin(", ", people.Select(n => "one " + n))
                .Append(". Count before drawing: no second figure with the face, hair, glasses or clothes of any of them. ")
                .Append("Every other person is someone else, who could not be mistaken for them: other age or sex, other hair, ")
                .Append("other colours of clothes.");
        text.Append("\nShow the action as it happens, in the place described, with people reacting and looking at one another. ")
            .Append("Choose framing and light as the words suggest; where they ask for several shots, draw the single most telling one.")
            .Append("\nOne picture filling the whole frame: no panels, borders or frames. No written words, captions or speech ")
            .Append("bubbles: the words of the story are laid over the bottom later, so keep faces out of the lowest third and away ")
            .Append("from the top edge. The place is drawn all the way to the edges, never a blank background.");

        return new ScenePlan(slide.Id, slide.Title, text.ToString(), [.. shown.Select(a => a.File!), .. style],
            [.. shown.Select(a => a.Name)], [.. cast.Where(a => a.File is null).Select(a => a.Name)]);
    }

    /// <summary>
    /// The change that puts the picture on the slide: over the whole slide and behind everything, or in the place of the
    /// picture of the scene already there. Null when the slide is gone or the bytes are not a picture.
    /// </summary>
    public static CommandBatch? Place(DocumentSession session, ScenePlan plan, byte[] bytes, AssetProject assets)
    {
        if (session.Story.FindSlide(plan.SlideId) is not { } slide) return null;
        if (assets.Project.PixelGrid > 0) bytes = Pixels.Blocks(bytes, assets.Project.PixelGrid) ?? bytes;
        if (Pixels.Cover(bytes, slide.Size.Width / slide.Size.Height) is not { } picture) return null;

        var resource = session.Import(picture, "scene.png", ResourceKind.Image, "image/png");
        var semantics = new Semantics
        {
            Role = "illustration", Tags = [PictureTag, AssetsTag + assets.Name], Description = plan.Prompt.ReplaceLineEndings(" "),
        };
        var old = PictureOf(slide);
        var made = old is not null
            ? old with { Resource = resource.Id, Semantics = semantics }
            : new ImageObject
            {
                Id = $"img-{StoryPoint.Model.Ids.New("p")}", Name = "Picture of the scene", Resource = resource.Id,
                Frame = new Rect(0, 0, slide.Size.Width, slide.Size.Height), Semantics = semantics,
            };
        var commands = new List<ICommand>();
        if (session.Story.Resources.All(r => r.Id != resource.Id)) commands.Add(new AddResource(resource));
        commands.Add(new Rewrite(story => story.ReplaceSlide(plan.SlideId, s => s with
        {
            Objects = old is null ? s.Objects.Insert(0, made) : s.Objects.Replace(s.Objects.First(o => o.Id == made.Id), made),
        })));
        return new CommandBatch($"Picture of {plan.Title}", [.. commands], ChangeOrigin.Assistant);
    }
}

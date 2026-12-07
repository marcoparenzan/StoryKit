using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryWords;

namespace StoryPoint.Stories;

/// <summary>A change of the whole document, undone in one step.</summary>
public sealed record Rewrite(Func<Story, Story> Change) : ICommand
{
    public Story Apply(Story story) => Change(story);
}

/// <summary>What bringing a story did.</summary>
/// <param name="Gone">Slides of scenes that are no longer in the story; they are left as they are.</param>
public sealed record Brought(int Added, int Updated, int Gone);

/// <summary>
/// One slide for each scene of a story, with a title slide and a closing one. Slides are known by the id of their
/// scene: bringing the story again updates the texts taken from it and leaves everything else.
/// </summary>
public static class FromWords
{
    private const string Prefix = "words-";
    private const string TitleSlide = Prefix + "title";
    private const string EndSlide = Prefix + "end";

    // The settings that are not inside another one name the parts of the story, such as the two worlds.
    private static List<string> Worlds(WordsProject words) =>
    [
        .. words.Nodes.Where(n => n.Kind == NodeKind.Setting && n.Id != "settings"
                && words.Find(n.Parent) is var holder && (holder is null || holder.Id == "settings" || holder.Kind != NodeKind.Setting))
            .Select(n => n.Title),
    ];

    public static string Title(WordsProject words)
    {
        var story = words.Nodes.FirstOrDefault(n => n.Kind == NodeKind.Story)?.Text ?? "";
        var line = story.Split('\n').FirstOrDefault(l => l.StartsWith("Titolo", StringComparison.OrdinalIgnoreCase)
            || l.StartsWith("Title", StringComparison.OrdinalIgnoreCase));
        return line?.Split(':', 2) is [_, var title] && title.Trim().Length > 0 ? title.Trim() : words.Name;
    }

    public static (ICommand Command, Brought Result) Bring(Story story, WordsProject words)
    {
        var scenes = SceneText.ScenesOf(words);
        if (scenes.Count == 0) throw new CommandException("The story has no scene.");
        var known = story.Slides.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var added = scenes.Count(s => !known.Contains(Prefix + s.Id));
        var wanted = scenes.Select(s => Prefix + s.Id).ToHashSet(StringComparer.Ordinal);
        var gone = known.Count(id => id.StartsWith(Prefix, StringComparison.Ordinal) && id is not (TitleSlide or EndSlide) && !wanted.Contains(id));
        return (new Rewrite(s => Compose(s, words, scenes)), new Brought(added, scenes.Count - added, gone));
    }

    private static Story Compose(Story story, WordsProject words, IReadOnlyList<Node> scenes)
    {
        var title = Title(words);
        var size = story.Metadata.DefaultSlideSize;
        var worlds = Worlds(words);
        var sections = story.Sections.Select(s => (s.Id, s.Name, Section: s, Slides: s.Slides.ToList())).ToList();
        // The empty slide a new document starts with gives way.
        foreach (var section in sections)
            section.Slides.RemoveAll(s => s.Title == "Slide 1" && s.Objects.IsEmpty && s.Description is null && s.Notes is null);

        List<Slide> Part(string name, int after)
        {
            var index = sections.FindIndex(s => s.Name == name);
            if (index >= 0) return sections[index].Slides;
            var n = 1;
            while (sections.Any(s => s.Id == $"{Prefix}part-{n}")) n++;
            var section = new Section { Id = $"{Prefix}part-{n}", Name = name };
            sections.Insert(Math.Min(after + 1, sections.Count), (section.Id, name, section, []));
            return sections[Math.Min(after + 1, sections.Count - 1)].Slides;
        }
        (int Section, int Slide) Find(string id)
        {
            for (var i = 0; i < sections.Count; i++)
                if (sections[i].Slides.FindIndex(s => s.Id == id) is >= 0 and var at) return (i, at);
            return (-1, -1);
        }

        var world = "Story";
        var previous = "";
        foreach (var scene in scenes)
        {
            var text = SceneText.Read(scene.Text);
            world = worlds.Select(w => (Name: w, At: text.Setting.IndexOf(w, StringComparison.OrdinalIgnoreCase)))
                .Where(w => w.At >= 0).OrderBy(w => w.At).Select(w => w.Name).FirstOrDefault() ?? world;
            var id = Prefix + scene.Id;
            var line = text.Told.Length > 0 ? text.Told.ReplaceLineEndings(" ") : text.Line.Length > 0 ? text.Line : scene.Title;
            var description = text.Rest.Length > 0 ? RichText.Plain(text.Rest) : null;
            var notes = text.Action.Length > 0 ? RichText.Plain(text.Action) : null;
            var (at, index) = Find(id);
            if (at >= 0)
            {
                var slide = sections[at].Slides[index];
                sections[at].Slides[index] = slide with
                {
                    Title = scene.Title, Description = description, Notes = notes,
                    Objects = Put(slide.Objects, Caption(id, slide.Size, line)),
                };
            }
            else
            {
                var made = new Slide
                {
                    Id = id, Title = scene.Title, Size = size, Description = description, Notes = notes,
                    Objects = [Caption(id, size, line)],
                };
                var (before, place) = Find(previous);
                var part = Part(world, before);
                if (before >= 0 && ReferenceEquals(sections[before].Slides, part)) part.Insert(place + 1, made);
                else part.Add(made);
            }
            previous = id;
        }

        foreach (var (id, text, first) in new[] { (TitleSlide, title, true), (EndSlide, title, false) })
        {
            var (at, index) = Find(id);
            if (at >= 0)
            {
                var slide = sections[at].Slides[index];
                sections[at].Slides[index] = slide with { Objects = Put(slide.Objects, Heading(id, slide.Size, text)) };
                continue;
            }
            var made = new Slide { Id = id, Title = first ? "Titolo" : "Fine", Size = size, Objects = [Heading(id, size, text)] };
            var target = sections.FindIndex(s => s.Slides.Any(x => x.Id.StartsWith(Prefix, StringComparison.Ordinal)));
            if (first) sections[target].Slides.Insert(0, made);
            else sections.Last(s => s.Slides.Any(x => x.Id.StartsWith(Prefix, StringComparison.Ordinal))).Slides.Add(made);
        }

        return story with
        {
            Metadata = story.Metadata.Title == "Untitled" ? story.Metadata with { Title = title } : story.Metadata,
            Sections = [.. sections.Where(s => s.Slides.Count > 0).Select(s => s.Section with { Slides = [.. s.Slides] })],
        };
    }

    // A text of the story keeps the place and the look the person gave it; only its words change.
    private static ImmutableArray<VisualObject> Put(ImmutableArray<VisualObject> objects, TextObject made)
    {
        var index = objects.ToList().FindIndex(o => o.Id == made.Id);
        if (index < 0) return objects.Add(made);
        if (objects[index] is not TextObject old || old.Body.PlainText == made.Body.PlainText) return objects;
        // A box the person did not move takes the height of the new words.
        var untouched = made.Semantics?.Role == "caption" && old.Frame.X == made.Frame.X && old.Frame.Width == made.Frame.Width
            && Math.Abs(old.Frame.Bottom - made.Frame.Bottom) < 0.5;
        return objects.SetItem(index, old with { Body = made.Body, Frame = untouched ? made.Frame : old.Frame });
    }

    private static RichText Centered(string text) => new()
    {
        Paragraphs = [new Paragraph { Align = TextAlign.Center, Runs = [new Run { Text = text }] }],
    };

    // A sentence is written large; a scene as told, smaller, in a box as high as its lines need.
    private static Rect CaptionFrame(Size size, string text)
    {
        var letter = CaptionLetter(size, text);
        var lines = Math.Max(1, Math.Ceiling(text.Length * letter * 0.52 / (size.Width * 0.88)));
        var height = Math.Min(size.Height * 0.45, Math.Max(size.Height * 0.17, lines * letter * 1.3 + letter * 1.2));
        return new Rect(size.Width * 0.04, size.Height * 0.97 - height, size.Width * 0.92, height);
    }

    private static double CaptionLetter(Size size, string text) => Math.Round(size.Height * (text.Length > 160 ? 0.035 : 0.043));

    private static TextObject Caption(string slide, Size size, string text) => new()
    {
        Id = slide + "-line",
        Name = "Words of the scene",
        Frame = CaptionFrame(size, text),
        Body = Centered(text),
        VerticalAlign = VerticalAlign.Middle,
        Props = new TextProps { Size = CaptionLetter(size, text), Color = "#FFFFFF" },
        Paint = new Paint { Fill = "#000000B8", CornerRadius = 10 },
        Semantics = new Semantics { Role = "caption" },
    };

    private static TextObject Heading(string slide, Size size, string text) => new()
    {
        Id = slide + "-line",
        Name = "Title",
        Frame = new Rect(size.Width * 0.08, size.Height * 0.36, size.Width * 0.84, size.Height * 0.28),
        Body = Centered(text),
        VerticalAlign = VerticalAlign.Middle,
        Props = new TextProps { Size = Math.Round(size.Height * 0.09), Bold = true, Color = "#1B1F24" },
        Semantics = new Semantics { Role = "title" },
    };
}

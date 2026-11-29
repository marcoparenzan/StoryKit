using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.Application;

/// <summary>Copied objects, with what is needed to paste them into this or another document.</summary>
public sealed record ClipboardContent(
    string SourceSlide,
    ImmutableArray<VisualObject> Objects,
    Styles Styles,
    ImmutableArray<(Resource Resource, ImmutableArray<byte> Bytes)> Resources)
{
    public static ClipboardContent? Copy(DocumentSession session, string slideId, IReadOnlyCollection<string> ids)
    {
        if (session.Story.FindSlide(slideId) is not { } slide) return null;
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        // Objects selected inside a group are copied with slide coordinates.
        var objects = Collect(slide.Objects).ToImmutableArray();
        if (objects.IsEmpty) return null;

        var resources = objects.UsedResources().Distinct()
            .Select(id => (session.Story.Resources.First(r => r.Id == id), session.Content(id)!.Value))
            .ToImmutableArray();
        return new ClipboardContent(slideId, objects, session.Story.Styles, resources);

        IEnumerable<VisualObject> Collect(IEnumerable<VisualObject> items)
        {
            foreach (var item in items)
                if (wanted.Contains(item.Id)) yield return item;
                else if (item is GroupObject group)
                    foreach (var found in Collect(group.Children)) yield return Groups.ToParent(group, found);
        }
    }

    /// <summary>The batch that pastes the content, and the ids of the new top-level objects.</summary>
    public (CommandBatch Batch, ImmutableArray<string> Ids) Paste(DocumentSession session, string slideId, double offset)
    {
        var story = session.Story;
        var commands = ImmutableArray.CreateBuilder<ICommand>();
        var resourceIds = new Dictionary<string, string>();
        foreach (var (resource, bytes) in Resources)
        {
            var imported = session.Import(bytes.AsSpan(), Path.GetFileName(resource.Path), resource.Kind, resource.MediaType);
            resourceIds[resource.Id] = imported.Id;
            if (story.Resources.All(r => r.Id != imported.Id)) commands.Add(new AddResource(imported));
        }

        var target = story.FindSlide(slideId);
        var onSlide = target?.Objects.Flatten().Select(o => o.Id).ToHashSet() ?? [];
        var copies = Cloner.Objects(Objects, onSlide.Contains, out _);
        var shift = slideId == SourceSlide ? offset : 0;
        copies = [.. copies.Select(o => Adapt(o, story, resourceIds)).Select(o => o with { Frame = o.Frame.Translate(shift, shift) })];
        commands.Add(new AddObjects(slideId, copies));
        return (new CommandBatch("Paste", commands.ToImmutable()), [.. copies.Select(o => o.Id)]);
    }

    /// <summary>Points to the resources of the destination, and turns styles and colors it does not have into local values.</summary>
    private VisualObject Adapt(VisualObject o, Story destination, IReadOnlyDictionary<string, string> resources)
    {
        string? Color(string? value) =>
            value is { } v && v.StartsWith(Colors.PalettePrefix, StringComparison.Ordinal)
            && destination.Styles.Colors.All(c => c.Id != v[Colors.PalettePrefix.Length..])
                ? Styles.Colors.FirstOrDefault(c => c.Id == v[Colors.PalettePrefix.Length..])?.Value
                : value;
        Paint PaintIn(Paint p) => p with { Fill = Color(p.Fill), Stroke = Color(p.Stroke) };
        TextProps TextIn(TextProps p) => p with { Color = Color(p.Color) };

        switch (o)
        {
            case TextObject or CodeObject when o.Style is not null && destination.Styles.TextStyle(o.Style) is null:
                var textStyle = Styles.TextStyle(o.Style)?.Props ?? TextProps.None;
                o = o switch
                {
                    TextObject t => t with { Style = null, Props = textStyle.With(t.Props) },
                    CodeObject c => c with { Style = null, Props = textStyle.With(c.Props) },
                    _ => o,
                };
                break;
            case ShapeObject or LineObject or ImageObject or SlideObject when o.Style is not null && destination.Styles.ShapeStyle(o.Style) is null:
                var paint = Styles.ShapeStyle(o.Style)?.Paint ?? Paint.None;
                o = o switch
                {
                    ShapeObject s => s with { Style = null, Paint = paint.With(s.Paint) },
                    LineObject l => l with { Style = null, Paint = paint.With(l.Paint) },
                    ImageObject i => i with { Style = null, Paint = paint.With(i.Paint) },
                    SlideObject s => s with { Style = null, Paint = paint.With(s.Paint) },
                    _ => o,
                };
                break;
        }

        return o switch
        {
            TextObject t => t with
            {
                Props = TextIn(t.Props), Paint = PaintIn(t.Paint),
                Body = t.Body with { Paragraphs = [.. t.Body.Paragraphs.Select(p => p with { Runs = [.. p.Runs.Select(r => r with { Props = TextIn(r.Props) })] })] },
            },
            CodeObject c => c with
            {
                Props = TextIn(c.Props),
                Resource = c.Resource is null ? null : resources[c.Resource],
                // A script of another document cannot be referenced here.
                Run = c.Run?.Script is { } script && destination.Scripts.All(s => s.Id != script) ? null : c.Run,
            },
            ImageObject i => i with { Resource = resources[i.Resource], Paint = PaintIn(i.Paint) },
            ShapeObject s => s with { Paint = PaintIn(s.Paint) },
            LineObject l => l with { Paint = PaintIn(l.Paint) },
            GroupObject g => g with { Children = [.. g.Children.Select(c => Adapt(c, destination, resources))] },
            // The copied slide needs no styles; only its files have other ids in the destination.
            SlideObject s => s with { Paint = PaintIn(s.Paint), Content = Moved(s.Content, resources) },
            _ => o,
        };
    }

    private static Slide Moved(Slide slide, IReadOnlyDictionary<string, string> resources) => slide with
    {
        Background = slide.Background is { Image: { } image } background ? background with { Image = resources[image] } : slide.Background,
        Objects = Tree.Rewrite(slide.Objects, o => o switch
        {
            ImageObject i => i with { Resource = resources[i.Resource] },
            CodeObject { Resource: { } code } c => c with { Resource = resources[code] },
            SlideObject s => s with { Content = Moved(s.Content, resources) },
            _ => o,
        }),
    };
}

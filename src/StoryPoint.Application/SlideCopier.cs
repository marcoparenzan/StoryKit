using System.Collections.Immutable;
using StoryPoint.Animation;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Model;

namespace StoryPoint.Application;

/// <summary>
/// Makes slides of one document usable inside another one, as the content of a <see cref="SlideObject"/>. A copy
/// shows the slide as a static output does, owes nothing to the styles of either document, and brings its files along.
/// One copier serves one batch: <see cref="Commands"/> has to run with the commands that use the copies.
/// </summary>
public sealed class SlideCopier(DocumentSession destination)
{
    private readonly Dictionary<(string Hash, ResourceKind Kind), Resource> imported = new();
    private readonly List<ICommand> commands = [];

    /// <summary>Adds to the destination the files the copies made so far need.</summary>
    public IReadOnlyList<ICommand> Commands => commands;

    /// <summary>Whether two copies show the same thing.</summary>
    public static bool Same(Slide a, Slide b) => Written(a) == Written(b);

    private static string Written(Slide slide) =>
        StoryYaml.Write(new Story { Id = "comparison", Sections = [new Section { Id = "section", Slides = [slide] }] });

    public Slide Copy(DocumentSession source, Slide slide)
    {
        var shown = Timeline.Static(slide);
        var styles = source.Story.Styles;
        string File(string id) => Bring(source, id);
        // Relations may only point to what travels with the copy.
        var kept = Visible(shown.Objects);
        var ids = kept.Flatten().Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        var background = shown.Background;
        return new Slide
        {
            Id = slide.Id,
            Title = slide.Title,
            Size = slide.Size,
            Description = slide.Description,
            Background = background is null ? null : new SlideBackground
            {
                Color = Literal(styles, background.Color),
                Image = background.Image is { } image ? File(image) : null,
            },
            Objects = [.. kept.Select(o => Detach(source, o, ids))],
        };
    }

    /// <summary>What can be seen: hidden objects stay where they were made.</summary>
    private static ImmutableArray<VisualObject> Visible(ImmutableArray<VisualObject> objects) =>
    [
        .. objects.Where(o => !o.Hidden)
            .Select(o => o is GroupObject g ? g with { Children = Visible(g.Children) } : o)
            .Where(o => o is not GroupObject { Children.IsEmpty: true }),
    ];

    private static string? Literal(Styles styles, string? color) =>
        color is { } value && value.StartsWith(Colors.PalettePrefix, StringComparison.Ordinal)
            ? styles.Colors.FirstOrDefault(c => c.Id == value[Colors.PalettePrefix.Length..])?.Value
            : color;

    /// <summary>Turns shared styles and palette colors into values of the object itself.</summary>
    private VisualObject Detach(DocumentSession source, VisualObject o, IReadOnlySet<string> ids)
    {
        var styles = source.Story.Styles;
        Paint PaintOf(Paint local)
        {
            var paint = (styles.ShapeStyle(o.Style)?.Paint ?? Paint.None).With(local);
            return paint with { Fill = Literal(styles, paint.Fill), Stroke = Literal(styles, paint.Stroke) };
        }
        // A text box keeps its own paint: its style is a text style.
        Paint Own(Paint p) => p with { Fill = Literal(styles, p.Fill), Stroke = Literal(styles, p.Stroke) };
        TextProps Text(TextProps p) => p with { Color = Literal(styles, p.Color) };
        TextProps Styled(TextProps local) => Text((styles.TextStyle(o.Style)?.Props ?? TextProps.None).With(local));

        VisualObject result = o switch
        {
            TextObject t => t with
            {
                Props = Styled(t.Props), Paint = Own(t.Paint),
                Body = t.Body with { Paragraphs = [.. t.Body.Paragraphs.Select(p => p with { Runs = [.. p.Runs.Select(r => r with { Props = Text(r.Props) })] })] },
            },
            // The scripts stay behind, so there is nothing to run.
            CodeObject c => c with { Props = Styled(c.Props), Resource = c.Resource is { } code ? Bring(source, code) : null, Run = null },
            ImageObject i => i with { Paint = PaintOf(i.Paint), Resource = Bring(source, i.Resource) },
            ShapeObject s => s with { Paint = PaintOf(s.Paint) },
            LineObject l => l with { Paint = PaintOf(l.Paint) },
            SlideObject inner => inner with { Paint = PaintOf(inner.Paint), Content = Copy(source, inner.Content) },
            GroupObject g => g with { Children = [.. g.Children.Select(child => Detach(source, child, ids))] },
            _ => o,
        };
        return result with
        {
            Style = null,
            Continuity = null,
            Semantics = result.Semantics is { } meaning ? meaning with { Relations = meaning.Relations.RemoveAll(r => !ids.Contains(r.Target)) } : null,
        };
    }

    /// <summary>Makes a file of the source available in the destination and returns its id there.</summary>
    private string Bring(DocumentSession source, string id)
    {
        var resource = source.Story.Resources.FirstOrDefault(r => r.Id == id);
        if (resource is null || source.Content(id) is not { } bytes) throw new DocumentFormatException($"A file of the other document is missing ('{id}').");
        var key = (resource.Sha256, resource.Kind);
        if (!imported.TryGetValue(key, out var brought))
        {
            brought = destination.Import(bytes.AsSpan(), Path.GetFileName(resource.Path), resource.Kind, resource.MediaType);
            if (destination.Story.Resources.All(r => r.Id != brought.Id)) commands.Add(new AddResource(brought));
            imported[key] = brought;
        }
        return brought.Id;
    }
}

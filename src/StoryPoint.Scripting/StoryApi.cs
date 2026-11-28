using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.Scripting;

/// <summary>
/// What a script sees as <c>story</c>: the document and the means to change it. Every change is one of the commands the
/// editor uses; the script works on a copy, and the changes are applied to the real document after it ends.
/// </summary>
public sealed class StoryApi
{
    public const int MaxCommands = 1000;

    private readonly List<ICommand> commands = [];
    private readonly List<string> played = [];
    private readonly string? currentSlide;
    private readonly string[] selected;

    public StoryApi(Story story, string? currentSlideId = null, string[]? selectedIds = null)
    {
        Document = story;
        currentSlide = currentSlideId;
        selected = selectedIds ?? [];
    }

    /// <summary>The document as the script has changed it so far.</summary>
    public Story Document { get; private set; }
    internal IReadOnlyList<ICommand> Commands => commands;
    internal IReadOnlyList<string> Played => played;

    /// <summary>Applies any command. Throws if the document does not accept it.</summary>
    public void Execute(ICommand command)
    {
        if (commands.Count >= MaxCommands) throw new InvalidOperationException($"A script can make at most {MaxCommands} changes.");
        var next = new CommandBatch("Script", [command], ChangeOrigin.Script).Apply(Document);
        if (ReferenceEquals(next, Document)) return;
        Document = next;
        commands.Add(command);
    }

    public string Title
    {
        get => Document.Metadata.Title;
        set => Execute(new SetDocumentTitle(value));
    }

    public SlideApi[] Slides => [.. Document.Slides.Select(s => new SlideApi(this, s.Id))];

    /// <summary>The slide that was on screen when the script was started.</summary>
    public SlideApi CurrentSlide => currentSlide is not null && Document.FindSlide(currentSlide) is not null
        ? new SlideApi(this, currentSlide)
        : Slides.FirstOrDefault() ?? throw new InvalidOperationException("The document has no slide.");

    public SlideApi Slide(string id) => Document.FindSlide(id) is not null ? new SlideApi(this, id)
        : throw new InvalidOperationException($"There is no slide '{id}'.");

    public SlideApi AddSlide(string title, double width = 960, double height = 540)
    {
        var id = Ids.New("slide");
        Execute(new AddSlide(new Slide { Id = id, Title = title, Size = new Size(width, height) }));
        return new SlideApi(this, id);
    }

    public ObjectApi Object(string id) => Document.FindObject(id) is not null ? new ObjectApi(this, id)
        : throw new InvalidOperationException($"There is no object '{id}'.");

    public ObjectApi[] Selected => [.. selected.Where(id => Document.FindObject(id) is not null).Select(id => new ObjectApi(this, id))];

    public ObjectApi[] FindByRole(string role) =>
    [
        .. Document.Slides.SelectMany(s => s.Objects.Flatten())
            .Where(o => string.Equals(o.Semantics?.Role, role, StringComparison.OrdinalIgnoreCase))
            .Select(o => new ObjectApi(this, o.Id)),
    ];

    /// <summary>Asks the editor to play an animation sequence after the script ends.</summary>
    public void Play(string sequenceId)
    {
        if (Document.Slides.All(s => s.Timeline.All(q => q.Id != sequenceId)))
            throw new InvalidOperationException($"There is no animation sequence '{sequenceId}'.");
        played.Add(sequenceId);
    }
}

public sealed class SlideApi(StoryApi story, string id)
{
    private Slide Value => story.Document.FindSlide(id) ?? throw new InvalidOperationException($"The slide '{id}' no longer exists.");

    public string Id => id;
    public double Width => Value.Size.Width;
    public double Height => Value.Size.Height;

    public string Title
    {
        get => Value.Title;
        set => story.Execute(new SetSlideProperties(id, value, Value.Background, Value.Border));
    }

    public string Background
    {
        get => Value.Background?.Color ?? "#FFFFFF";
        set => story.Execute(new SetSlideProperties(id, Value.Title, (Value.Background ?? new SlideBackground()) with { Color = value }, Value.Border));
    }

    public string Description
    {
        get => Value.Description?.PlainText ?? "";
        set => story.Execute(new SetSlideTexts(id, value.Length == 0 ? null : RichText.Plain(value), Value.Notes));
    }

    public string Notes
    {
        get => Value.Notes?.PlainText ?? "";
        set => story.Execute(new SetSlideTexts(id, Value.Description, value.Length == 0 ? null : RichText.Plain(value)));
    }

    public ObjectApi[] Objects => [.. Value.Objects.Select(o => new ObjectApi(story, o.Id))];

    public void Resize(double width, double height, bool scale = true) =>
        story.Execute(new ResizeSlide(id, new Size(width, height), scale ? ResizeMode.Scale : ResizeMode.Keep));

    public void Delete() => story.Execute(new DeleteSlides([id]));

    private ObjectApi Add(VisualObject item)
    {
        story.Execute(new AddObjects(id, [item]));
        return new ObjectApi(story, item.Id);
    }

    public ObjectApi AddText(string text, double x, double y, double width, double height, string? style = null, string? role = null) =>
        Add(new TextObject
        {
            Id = Ids.New("obj"), Frame = new Rect(x, y, width, height), Body = RichText.Plain(text),
            Style = style ?? story.Document.Styles.TextStyle("body")?.Id,
            Semantics = role is null ? null : new Semantics { Role = role },
        });

    public ObjectApi AddShape(string geometry, double x, double y, double width, double height, string fill = "#0B6E99") =>
        Add(new ShapeObject { Id = Ids.New("obj"), Frame = new Rect(x, y, width, height), Geometry = geometry, Paint = new Paint { Fill = fill } });

    public ObjectApi AddLine(double x1, double y1, double x2, double y2, bool arrow = false, string color = "#1B1F24", double thickness = 3) =>
        Add(new LineObject
        {
            Id = Ids.New("obj"), Frame = new Rect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1)),
            FlipX = x2 < x1, FlipY = y2 < y1, EndCap = arrow ? "arrow" : "none", Paint = new Paint { Stroke = color, StrokeWidth = thickness },
        });

    public ObjectApi AddCode(string language, string source, double x, double y, double width, double height) =>
        Add(new CodeObject
        {
            Id = Ids.New("obj"), Frame = new Rect(x, y, width, height), Language = language,
            Source = source.ReplaceLineEndings("\n"), Semantics = new Semantics { Role = "code-example" },
        });

    /// <summary>
    /// Animates one property of an object of this slide between two values. The property is x, y, width, height,
    /// rotation or opacity; the trigger enter, advance or command. Returns the id of the new sequence.
    /// </summary>
    public string Animate(string objectId, string property, double from, double to, double durationMs, double delayMs = 0,
        string trigger = "enter", string easing = "ease-in-out")
    {
        if (!Enum.TryParse<AnimatedProperty>(property, true, out var animated) || !Enum.IsDefined(animated))
            throw new ArgumentException($"'{property}' cannot be animated.");
        if (!Enum.TryParse<SequenceTrigger>(trigger, true, out var start) || !Enum.IsDefined(start))
            throw new ArgumentException($"'{trigger}' is not a trigger.");
        var sequence = new AnimationSequence
        {
            Id = Ids.New("seq"), Trigger = start,
            Steps =
            [
                new AnimationStep
                {
                    Animations =
                    [
                        new Animate
                        {
                            Target = objectId, Property = animated, DurationMs = durationMs, DelayMs = delayMs, Easing = easing,
                            Keys = [new Keyframe(0, from), new Keyframe(1, to)],
                        },
                    ],
                },
            ],
        };
        story.Execute(new SetTimeline(id, Value.Timeline.Add(sequence)));
        return sequence.Id;
    }
}

public sealed class ObjectApi(StoryApi story, string id)
{
    private VisualObject Value => story.Document.FindObject(id)?.Object ?? throw new InvalidOperationException($"The object '{id}' no longer exists.");

    public string Id => id;
    public string Type => Value.GetType().Name.Replace("Object", "").ToLowerInvariant();

    private void Frame(Func<Rect, Rect> change) => story.Execute(new SetFrames([new FrameChange(id, change(Value.Frame), Value.Rotation)]));

    public double X { get => Value.Frame.X; set => Frame(f => f with { X = value }); }
    public double Y { get => Value.Frame.Y; set => Frame(f => f with { Y = value }); }
    public double Width { get => Value.Frame.Width; set => Frame(f => f with { Width = value }); }
    public double Height { get => Value.Frame.Height; set => Frame(f => f with { Height = value }); }
    public double Rotation { get => Value.Rotation; set => story.Execute(new SetFrames([new FrameChange(id, Value.Frame, value)])); }
    public double Opacity { get => Value.Opacity; set => story.Execute(new SetAppearance([id]) { Opacity = value }); }

    public void Move(double dx, double dy) => story.Execute(new MoveObjects([id], dx, dy));

    /// <summary>The words of a text box, or the source of a code block.</summary>
    public string Text
    {
        get => Value switch
        {
            TextObject t => t.Body.PlainText,
            CodeObject c => c.Source ?? "",
            _ => throw new InvalidOperationException("This object has no text."),
        };
        set
        {
            if (Value is TextObject t)
            {
                var paragraph = t.Body.Paragraphs.FirstOrDefault() ?? new Paragraph();
                var props = paragraph.Runs.FirstOrDefault()?.Props ?? TextProps.None;
                var plain = RichText.Plain(value);
                story.Execute(new SetText(id, new RichText
                {
                    Paragraphs = [.. plain.Paragraphs.Select(p => paragraph with { Runs = [.. p.Runs.Select(r => r with { Props = props })] })],
                }));
            }
            else if (Value is CodeObject c)
                story.Execute(new SetCode(id, c.Language, value) { LineNumbers = c.LineNumbers, Highlight = c.Highlight, Overflow = c.Overflow, Theme = c.Theme });
            else throw new InvalidOperationException("This object has no text.");
        }
    }

    public string Role
    {
        get => Value.Semantics?.Role ?? "";
        set => story.Execute(new SetSemantics(id, (Value.Semantics ?? new Semantics()) with { Role = value.Length == 0 ? null : value }));
    }

    public void Fill(string color) => story.Execute(new SetAppearance([id]) { Paint = new Paint { Fill = color } });
    public void Border(string color, double thickness = 1) => story.Execute(new SetAppearance([id]) { Paint = new Paint { Stroke = color, StrokeWidth = thickness } });

    /// <summary>Character formatting of a text box or code block; arguments left out are not changed.</summary>
    public void Format(double size = 0, string? color = null, bool? bold = null, string? font = null) =>
        story.Execute(new FormatText([id], new TextProps { Size = size > 0 ? size : null, Color = color, Bold = bold, Font = font }));

    public void Delete() => story.Execute(new DeleteObjects([id]));
}

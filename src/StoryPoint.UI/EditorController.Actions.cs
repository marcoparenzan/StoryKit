using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Geometry;
using StoryPoint.Model;

namespace StoryPoint.UI;

/// <summary>Paragraphs read back from the text editing surface. <see cref="Source"/> says which original element they come from.</summary>
public sealed record EditedParagraph(int? Source, EditedRun[] Runs);

public sealed record EditedRun(string Text, string? Source);

public sealed partial class EditorController
{
    // ───── insertion ─────

    private void Insert(string label, VisualObject item, params ICommand[] before)
    {
        if (!HasSlide) return;
        if (Execute(label, [.. before, new AddObjects(Slide.Id, [item])])) Select(item.Id);
    }

    /// <summary>A frame in the middle of the slide, a little further down for each insertion on the same spot.</summary>
    private Rect Centered(double widthFraction, double heightFraction)
    {
        var size = Slide.Size;
        var (w, h) = (Math.Round(size.Width * widthFraction), Math.Round(size.Height * heightFraction));
        var frame = new Rect(Math.Round((size.Width - w) / 2), Math.Round((size.Height - h) / 2), w, h);
        while (Slide.Objects.Any(o => o.Frame.X == frame.X && o.Frame.Y == frame.Y))
            frame = frame.Translate(DuplicateOffset, DuplicateOffset);
        return frame;
    }

    private string? ShapeStyleId(string id) => Session.Story.Styles.ShapeStyle(id)?.Id;
    private string? TextStyleId(string id) => Session.Story.Styles.TextStyle(id)?.Id;

    public void InsertText() => Insert("Insert text", new TextObject
    {
        Id = Model.Ids.New("obj"), Frame = Centered(0.5, 0.15), Style = TextStyleId("body"),
        Body = RichText.Plain("Text"), Semantics = new Semantics { Role = "body" },
    });

    public void InsertShape(string geometry)
    {
        var size = Math.Min(Slide.Size.Width, Slide.Size.Height) * 0.3;
        var frame = Centered(size / Slide.Size.Width, size / Slide.Size.Height);
        var style = ShapeStyleId("filled");
        Insert("Insert shape", new ShapeObject
        {
            Id = Model.Ids.New("obj"), Frame = frame, Geometry = geometry, Style = style,
            Paint = style is null ? new Paint { Fill = "#0B6E99" } : Paint.None,
        });
    }

    public void InsertLine(bool arrow)
    {
        var frame = Centered(0.4, 0.001) with { Height = 0 };
        var style = ShapeStyleId("connector");
        Insert(arrow ? "Insert arrow" : "Insert line", new LineObject
        {
            Id = Model.Ids.New("obj"), Frame = frame, EndCap = arrow ? "arrow" : "none", Style = style,
            Paint = style is null ? new Paint { Stroke = "#1B1F24", StrokeWidth = 3 } : Paint.None,
        });
    }

    public void InsertCode() => Insert("Insert code", new CodeObject
    {
        Id = Model.Ids.New("obj"), Frame = Centered(0.7, 0.4), Language = "csharp", LineNumbers = true,
        Source = "Console.WriteLine(\"Hello\");", Semantics = new Semantics { Role = "code-example" },
    });

    public const int MaxImageBytes = 20 * 1024 * 1024;

    public void InsertImage(byte[] bytes, string fileName)
    {
        if (bytes.Length > MaxImageBytes || ImageInfo.Read(bytes) is not { } info)
        {
            Report("Only PNG, JPEG, GIF and WebP images up to 20 MB can be inserted.", error: true);
            return;
        }
        if (!HasSlide) return;
        var scale = Math.Min(1, Math.Min(Slide.Size.Width * 0.7 / info.Width, Slide.Size.Height * 0.7 / info.Height));
        var (w, h) = (Math.Round(info.Width * scale), Math.Round(info.Height * scale));
        var frame = new Rect(Math.Round((Slide.Size.Width - w) / 2), Math.Round((Slide.Size.Height - h) / 2), w, h);
        var resource = Session.Import(bytes, fileName, ResourceKind.Image, info.MediaType);
        ICommand[] add = Session.Story.Resources.Any(r => r.Id == resource.Id) ? [] : [new AddResource(resource)];
        Insert("Insert image", new ImageObject { Id = Model.Ids.New("obj"), Frame = frame, Resource = resource.Id, Name = Path.GetFileName(fileName) }, add);
    }

    // ───── actions on the selection ─────

    private void OnSelection(string label, Func<ImmutableArray<string>, ICommand> command)
    {
        if (selection.Count > 0) Execute(label, command(SelectionIds));
    }

    public void DeleteSelection() => OnSelection("Delete", ids => new DeleteObjects(ids));

    public void Copy()
    {
        if (ClipboardContent.Copy(Session, Slide.Id, selection) is not { } content) return;
        clipboard = content;
        Report($"Copied {content.Objects.Length} object(s).");
    }

    public void Cut()
    {
        Copy();
        DeleteSelection();
    }

    public bool CanPaste => clipboard is not null;

    public void Paste()
    {
        if (clipboard is null || !HasSlide) return;
        var (batch, ids) = clipboard.Paste(Session, Slide.Id, DuplicateOffset);
        if (!Execute(batch)) return;
        // The next paste on the same slide lands further on.
        clipboard = ClipboardContent.Copy(Session, Slide.Id, ids) ?? clipboard;
        Select(ids);
    }

    public void Duplicate()
    {
        if (ClipboardContent.Copy(Session, Slide.Id, selection) is not { } content) return;
        var (batch, ids) = content.Paste(Session, Slide.Id, DuplicateOffset);
        if (Execute(batch with { Label = "Duplicate" })) Select(ids);
    }

    private void Nudge(double dx, double dy)
    {
        var changes = Selected.Select(i =>
        {
            var local = new Vec(dx, dy).Rotate(-i.ParentRotation);
            return new FrameChange(i.Local.Id, i.Local.Frame.Translate(local.X, local.Y), i.Local.Rotation);
        }).ToImmutableArray();
        if (!changes.IsEmpty) Execute("Move", new SetFrames(changes));
    }

    /// <summary>Changes one value of the frame of every selected object.</summary>
    public void SetFrameValue(string property, double value)
    {
        if (!double.IsFinite(value) || selection.Count == 0) return;
        if (property is "width" or "height") value = Math.Max(value, 0);
        var changes = Selected.Select(i =>
        {
            var f = i.Local.Frame;
            // A copied slide keeps its proportions: one side decides the other.
            var ratio = i.Local is SlideObject copy ? copy.Content.Size.Height / copy.Content.Size.Width : (double?)null;
            return property switch
            {
                "x" => new FrameChange(i.Local.Id, f with { X = value }, i.Local.Rotation),
                "y" => new FrameChange(i.Local.Id, f with { Y = value }, i.Local.Rotation),
                "width" => new FrameChange(i.Local.Id, f with { Width = value, Height = ratio is { } r ? Math.Round(value * r, 3) : f.Height }, i.Local.Rotation),
                "height" => new FrameChange(i.Local.Id, f with { Height = value, Width = ratio is { } q ? Math.Round(value / q, 3) : f.Width }, i.Local.Rotation),
                _ => new FrameChange(i.Local.Id, f, value),
            };
        }).ToImmutableArray();
        Execute("Change frame", new SetFrames(changes));
    }

    public void SetOpacity(double value) => OnSelection("Opacity", ids => new SetAppearance(ids) { Opacity = Math.Clamp(value, 0, 1) });
    public void SetPaint(Paint paint) => OnSelection("Appearance", ids => new SetAppearance(ids) { Paint = paint });
    public void SetStyle(string? style) => OnSelection("Style", ids => new SetAppearance(ids) { SetStyle = true, Style = style });
    public void SetLineCaps(string start, string end) => OnSelection("Line ends", ids => new SetLineCaps(ids, start, end));
    public void SetGeometry(string geometry) => OnSelection("Shape", ids => new SetShapeGeometry(ids, geometry));
    public void Order(ZMove move) => OnSelection("Order", ids => new Reorder(ids, move));
    public void Align(AlignMode mode) => OnSelection("Align", ids => new AlignObjects(ids, mode));
    public void Distribute(DistributeAxis axis) => OnSelection("Distribute", ids => new DistributeObjects(ids, axis));

    public void GroupSelection()
    {
        if (selection.Count < 2) return;
        var id = Model.Ids.New("obj");
        if (Execute("Group", new GroupObjects(SelectionIds, id))) Select(id);
    }

    public void UngroupSelection()
    {
        var groups = Selected.Select(s => s.Local).OfType<GroupObject>().ToArray();
        if (groups.Length == 0) return;
        var children = groups.SelectMany(g => g.Children.Select(c => c.Id)).ToArray();
        if (Execute("Ungroup", [.. groups.Select(g => new Ungroup(g.Id))])) Select(children);
    }

    // ───── text ─────

    public string? EditingId { get; private set; }
    /// <summary>Grows whenever the text editing surface has to be rebuilt from the document.</summary>
    public int EditVersion { get; private set; }

    public void BeginTextEdit(string id)
    {
        if (Slide.FindObject(id) is not TextObject) return;
        EditingId = id;
        EditVersion++;
        Notify();
    }

    /// <summary>Stores what the editing surface contains; the editing stays open.</summary>
    public bool CommitText(IReadOnlyList<EditedParagraph> edited)
    {
        if (EditingId is null || Slide.FindObject(EditingId) is not TextObject target) return false;
        var body = Rebuild(target.Body, edited);
        if (Same(body, target.Body)) return true;
        return Execute("Edit text", new SetText(target.Id, body));
    }

    public void EndTextEdit()
    {
        EditingId = null;
        Notify();
    }

    private static bool Same(RichText a, RichText b) =>
        a.Paragraphs.Length == b.Paragraphs.Length
        && a.Paragraphs.Zip(b.Paragraphs).All(p => p.First with { Runs = p.Second.Runs } == p.Second && p.First.Runs.SequenceEqual(p.Second.Runs));

    /// <summary>
    /// Builds rich text from edited content, taking paragraph and character formatting from the element each part
    /// came from. New text typed outside any run takes the formatting of its neighbour.
    /// </summary>
    public static RichText Rebuild(RichText original, IReadOnlyList<EditedParagraph> edited)
    {
        Run? RunAt(string? source)
        {
            if (source?.Split(':') is not [var a, var b] || !int.TryParse(a, out var p) || !int.TryParse(b, out var r)) return null;
            return p >= 0 && p < original.Paragraphs.Length && r >= 0 && r < original.Paragraphs[p].Runs.Length ? original.Paragraphs[p].Runs[r] : null;
        }

        var previous = original.Paragraphs.FirstOrDefault() ?? new Paragraph();
        var result = ImmutableArray.CreateBuilder<Paragraph>();
        foreach (var paragraph in edited)
        {
            var source = paragraph.Source is { } i && i >= 0 && i < original.Paragraphs.Length ? original.Paragraphs[i] : previous;
            previous = source;
            var neighbour = paragraph.Runs.Select(r => RunAt(r.Source)).FirstOrDefault(r => r is not null)?.Props
                ?? source.Runs.LastOrDefault()?.Props ?? TextProps.None;
            var runs = paragraph.Runs.Select(r =>
            {
                var text = new string([.. r.Text.ReplaceLineEndings("\n").Where(c => !char.IsControl(c) || c is '\n' or '\t')]);
                neighbour = RunAt(r.Source)?.Props ?? neighbour;
                return new Run { Text = text, Props = neighbour };
            });
            result.Add(source with { Runs = RichTextEdit.Merge(runs) });
        }
        if (result.Count == 0) result.Add(previous with { Runs = [] });
        return new RichText { Paragraphs = result.ToImmutable() };
    }

    /// <summary>Formats the text range being edited, or all the text of the selected objects.</summary>
    public void FormatText(TextProps props, TextRange? range = null)
    {
        if (EditingId is { } id)
        {
            var command = new FormatText([id], props) { Range = range is { IsEmpty: false } ? range : null };
            if (Execute("Format text", command)) EditVersion++;
            Notify();
        }
        else OnSelection("Format text", ids => new FormatText(ids, props));
    }

    public void FormatParagraphs(Func<ImmutableArray<string>, FormatParagraphs> command, TextRange? range = null)
    {
        if (EditingId is { } id)
        {
            if (Execute("Format paragraph", command([id]) with { Range = range })) EditVersion++;
            Notify();
        }
        else OnSelection("Format paragraph", ids => command(ids));
    }
}

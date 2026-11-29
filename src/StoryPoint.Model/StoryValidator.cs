using System.Text.RegularExpressions;

namespace StoryPoint.Model;

/// <summary>A broken invariant. <see cref="Id"/> is the element it concerns, when there is one.</summary>
public sealed record Problem(string? Id, string Message)
{
    public override string ToString() => Id is null ? Message : $"{Id}: {Message}";
}

/// <summary>
/// The invariants of a document: unique ids, references to existing elements of the right kind, values in range,
/// safe package paths. Checked after loading a file and after every batch of commands.
/// </summary>
public static partial class StoryValidator
{
    public static IReadOnlyList<Problem> Validate(Story story)
    {
        var problems = new List<Problem>();
        var ids = new Dictionary<string, object>(StringComparer.Ordinal);

        void Fail(string? id, string message) => problems.Add(new Problem(id, message));
        void Register(string id, object element)
        {
            if (!Ids.IsValid(id)) Fail(id, "is not a valid id");
            else if (!ids.TryAdd(id, element)) Fail(id, "is used by more than one element");
        }

        // Pass 1: ids.
        Register(story.Id, story);
        foreach (var r in story.Resources) Register(r.Id, r);
        foreach (var c in story.Styles.Colors) Register(c.Id, c);
        foreach (var s in story.Styles.Text) Register(s.Id, s);
        foreach (var s in story.Styles.Shapes) Register(s.Id, s);
        var borders = story.Styles.SlideBorders.Select(s => s.Id).ToHashSet();
        foreach (var s in story.Styles.SlideBorders) Register(s.Id, s);
        foreach (var r in story.Rules) Register(r.Id, r);
        foreach (var s in story.Scripts) Register(s.Id, s);
        foreach (var section in story.Sections)
        {
            Register(section.Id, section);
            foreach (var slide in section.Slides)
            {
                Register(slide.Id, slide);
                foreach (var o in slide.Objects.Flatten()) Register(o.Id, o);
                foreach (var q in slide.Timeline) Register(q.Id, q);
            }
        }

        // Pass 2: references and values.
        void Ref<T>(string owner, string? id, string what) where T : class
        {
            if (id is not null && (!ids.TryGetValue(id, out var e) || e is not T)) Fail(owner, $"refers to {what} '{id}', which does not exist");
        }
        void Resource(string owner, string? id, ResourceKind kind)
        {
            if (id is not null && (!ids.TryGetValue(id, out var e) || e is not Resource r || r.Kind != kind))
                Fail(owner, $"refers to {kind.ToString().ToLowerInvariant()} resource '{id}', which does not exist");
        }
        void Color(string owner, string? color)
        {
            if (color is null) return;
            if (!Colors.IsValid(color)) Fail(owner, $"'{color}' is not a color");
            else if (color.StartsWith(Colors.PalettePrefix, StringComparison.Ordinal))
                Ref<NamedColor>(owner, color[Colors.PalettePrefix.Length..], "palette color");
        }
        void Finite(string owner, string name, params ReadOnlySpan<double> values)
        {
            foreach (var v in values) if (!double.IsFinite(v)) Fail(owner, $"{name} is not a finite number");
        }
        void NonNegative(string owner, string name, double? v)
        {
            if (v is { } x && (!double.IsFinite(x) || x < 0)) Fail(owner, $"{name} must be zero or more");
        }
        void Positive(string owner, string name, double? v)
        {
            if (v is { } x && (!double.IsFinite(x) || x <= 0)) Fail(owner, $"{name} must be greater than zero");
        }
        void Text(string owner, string? value)
        {
            if (value is not null && !IsStorable(value)) Fail(owner, "contains characters that cannot be stored");
        }
        void Props(string owner, TextProps p)
        {
            Positive(owner, "font size", p.Size);
            Color(owner, p.Color);
            Text(owner, p.Font);
        }
        void PaintCheck(string owner, Paint p)
        {
            Color(owner, p.Fill);
            Color(owner, p.Stroke);
            NonNegative(owner, "stroke width", p.StrokeWidth);
            NonNegative(owner, "corner radius", p.CornerRadius);
        }
        void Rich(string owner, RichText? text)
        {
            foreach (var p in text?.Paragraphs ?? [])
            {
                Positive(owner, "line spacing", p.LineSpacing);
                NonNegative(owner, "space before", p.SpaceBefore);
                NonNegative(owner, "space after", p.SpaceAfter);
                if (p.Level is < 0 or > 8) Fail(owner, "list level must be between 0 and 8");
                foreach (var run in p.Runs) { Text(owner, run.Text); Props(owner, run.Props); }
            }
        }

        Text(story.Id, story.Metadata.Title);
        Positive(story.Id, "default slide width", story.Metadata.DefaultSlideSize.Width);
        Positive(story.Id, "default slide height", story.Metadata.DefaultSlideSize.Height);

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in story.Resources)
        {
            if (!PackagePath.IsSafe(r.Path) || !r.Path.StartsWith("resources/", StringComparison.Ordinal))
                Fail(r.Id, $"'{r.Path}' is not a relative path under resources/");
            else if (!paths.Add(r.Path)) Fail(r.Id, $"path '{r.Path}' is used twice");
            if (!Sha256Pattern().IsMatch(r.Sha256)) Fail(r.Id, "sha256 must be 64 lower-case hexadecimal digits");
        }
        foreach (var c in story.Styles.Colors)
        {
            Color(c.Id, c.Value);
            if (c.Value.StartsWith(Colors.PalettePrefix, StringComparison.Ordinal)) Fail(c.Id, "a palette color must be a literal value");
        }
        foreach (var s in story.Styles.Text) Props(s.Id, s.Props);
        foreach (var s in story.Styles.Shapes.Concat(story.Styles.SlideBorders)) PaintCheck(s.Id, s.Paint);

        foreach (var rule in story.Rules)
        {
            if (rule.Scope == RuleScope.Section) Ref<Section>(rule.Id, rule.Target ?? "(none)", "section");
            else if (rule.Scope == RuleScope.Slide) Ref<Slide>(rule.Id, rule.Target ?? "(none)", "slide");
            else if (rule.Target is not null) Fail(rule.Id, "a document rule has no target");
            Ref<Script>(rule.Id, rule.Script, "script");
            Text(rule.Id, rule.Prompt);
            foreach (var a in rule.Apply)
            {
                foreach (var v in new[] { a.X, a.Y, a.Width, a.Height })
                    if (v is < 0 or > 1) Fail(rule.Id, "rule positions are fractions between 0 and 1");
                Ref<object>(rule.Id, a.Style, "style");
            }
        }
        foreach (var script in story.Scripts)
        {
            if (script.Source is null == script.Resource is null) Fail(script.Id, "needs either source or resource");
            Resource(script.Id, script.Resource, ResourceKind.Code);
            Text(script.Id, script.Source);
        }

        Color(story.Id, story.Presentation.Background);
        Resource(story.Id, story.Presentation.BackgroundImage, ResourceKind.Image);

        var layout = story.Layout;
        var page = layout.Page;
        Positive(story.Id, "page width", page.Size.Width);
        Positive(story.Id, "page height", page.Size.Height);
        foreach (var v in new[] { page.MarginTop, page.MarginRight, page.MarginBottom, page.MarginLeft, page.GapX, page.GapY })
            NonNegative(story.Id, "page margin or gap", v);
        Color(story.Id, page.Background);
        if (layout.Rows < 1 || layout.Columns < 1) Fail(story.Id, "grid rows and columns must be at least 1");
        Positive(story.Id, "default slide width on the page", layout.DefaultSlideWidth);
        var placed = new HashSet<string>();
        foreach (var p in layout.Placements)
        {
            Ref<Slide>(story.Id, p.Slide, "slide");
            if (!placed.Add(p.Slide)) Fail(p.Slide, "has two placements");
            Positive(p.Slide, "width on the page", p.Width);
        }

        foreach (var section in story.Sections) Text(section.Id, section.Name);
        foreach (var slide in story.Slides)
        {
            Positive(slide.Id, "width", slide.Size.Width);
            Positive(slide.Id, "height", slide.Size.Height);
            Text(slide.Id, slide.Title);
            Rich(slide.Id, slide.Description);
            Rich(slide.Id, slide.Notes);
            Color(slide.Id, slide.Background?.Color);
            Resource(slide.Id, slide.Background?.Image, ResourceKind.Image);
            if (slide.Border is { } border)
            {
                if (border.Style is not null && !borders.Contains(border.Style)) Fail(slide.Id, $"refers to slide border style '{border.Style}', which does not exist");
                PaintCheck(slide.Id, border.Paint);
            }
            if (!StaticStatePattern().IsMatch(slide.StaticState)) Fail(slide.Id, $"'{slide.StaticState}' is not a static state");
            NonNegative(slide.Id, "transition duration", slide.Transition?.DurationMs);

            var onSlide = slide.Objects.Flatten().Select(o => o.Id).ToHashSet();
            foreach (var o in slide.Objects.Flatten())
            {
                Finite(o.Id, "frame", o.Frame.X, o.Frame.Y, o.Frame.Width, o.Frame.Height);
                Finite(o.Id, "rotation", o.Rotation);
                NonNegative(o.Id, "width", o.Frame.Width);
                NonNegative(o.Id, "height", o.Frame.Height);
                if (o.Opacity is not (>= 0 and <= 1)) Fail(o.Id, "opacity must be between 0 and 1");
                Text(o.Id, o.Name);
                if (o.Semantics is { } semantics)
                {
                    Text(o.Id, semantics.Description);
                    foreach (var relation in semantics.Relations) Ref<VisualObject>(o.Id, relation.Target, "object");
                }
                switch (o)
                {
                    case TextObject t:
                        Ref<TextStyle>(o.Id, o.Style, "text style");
                        Rich(o.Id, t.Body); Props(o.Id, t.Props); PaintCheck(o.Id, t.Paint);
                        break;
                    case CodeObject c:
                        Ref<TextStyle>(o.Id, o.Style, "text style");
                        if (c.Source is null == c.Resource is null) Fail(o.Id, "needs either source or resource");
                        Resource(o.Id, c.Resource, ResourceKind.Code);
                        Text(o.Id, c.Source); Props(o.Id, c.Props);
                        if (c.Highlight is not null && !HighlightPattern().IsMatch(c.Highlight)) Fail(o.Id, $"'{c.Highlight}' is not a list of lines");
                        Ref<Script>(o.Id, c.Run?.Script, "script");
                        if (c.Run?.Output is { } output && !onSlide.Contains(output)) Fail(o.Id, $"output object '{output}' is not on the same slide");
                        break;
                    case ImageObject i:
                        Ref<ShapeStyle>(o.Id, o.Style, "shape style");
                        Resource(o.Id, i.Resource, ResourceKind.Image); PaintCheck(o.Id, i.Paint);
                        break;
                    case ShapeObject s:
                        Ref<ShapeStyle>(o.Id, o.Style, "shape style"); PaintCheck(o.Id, s.Paint);
                        break;
                    case LineObject l:
                        Ref<ShapeStyle>(o.Id, o.Style, "shape style"); PaintCheck(o.Id, l.Paint);
                        break;
                    case GroupObject g:
                        if (g.Children.IsEmpty) Fail(o.Id, "a group cannot be empty");
                        break;
                    case SlideObject s:
                        Ref<ShapeStyle>(o.Id, o.Style, "shape style"); PaintCheck(o.Id, s.Paint);
                        if (s.Source is { } source)
                        {
                            Text(o.Id, source.Document);
                            Text(o.Id, source.Slide);
                        }
                        // The copy is checked as a document of its own that has no styles: it must not need any.
                        var copy = new Story
                        {
                            Id = "copied-document", Resources = story.Resources,
                            Sections = [new Section { Id = "copied-section", Slides = [s.Content] }],
                        };
                        foreach (var problem in Validate(copy).Where(p => story.Resources.All(r => r.Id != p.Id)))
                            Fail(o.Id, $"in the copied slide, {problem}");
                        break;
                }
            }
            foreach (var sequence in slide.Timeline)
                foreach (var a in sequence.Steps.SelectMany(s => s.Animations))
                {
                    if (!onSlide.Contains(a.Target)) Fail(sequence.Id, $"animates '{a.Target}', which is not on the slide");
                    Positive(sequence.Id, "duration", a.DurationMs);
                    NonNegative(sequence.Id, "delay", a.DelayMs);
                    if (a.Keys.Length < 2) Fail(sequence.Id, "an animation needs at least two keyframes");
                    var last = -1.0;
                    foreach (var key in a.Keys)
                    {
                        if (key.At is < 0 or > 1 || key.At <= last || !double.IsFinite(key.Value))
                            Fail(sequence.Id, "keyframes need increasing positions between 0 and 1 and finite values");
                        last = key.At;
                    }
                }
        }
        return problems;
    }

    /// <summary>No control characters except tab and line feed, and no unpaired surrogates.</summary>
    public static bool IsStorable(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { i++; continue; }
            if (char.IsSurrogate(c) || c is '￾' or '￿' || (char.IsControl(c) && c is not '\t' and not '\n')) return false;
        }
        return true;
    }

    [GeneratedRegex(@"\A[0-9a-f]{64}\z")] private static partial Regex Sha256Pattern();
    [GeneratedRegex(@"\A(initial|final|step:[0-9]+@[0-9]+ms)\z")] private static partial Regex StaticStatePattern();
    [GeneratedRegex(@"\A[0-9]+(-[0-9]+)?(,[0-9]+(-[0-9]+)?)*\z")] private static partial Regex HighlightPattern();
}

/// <summary>Rules for paths inside a document package.</summary>
public static class PackagePath
{
    private static readonly string[] Reserved =
        ["con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
         "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"];

    /// <summary>Relative, '/' separated, with no '.' or '..' segments and nothing a file system would reinterpret.</summary>
    public static bool IsSafe(string path) =>
        path.Length is > 0 and <= 240 && path.Split('/').All(segment =>
            segment.Length > 0 && segment is not "." and not ".." && !segment.EndsWith('.') && !segment.EndsWith(' ')
            && segment.All(c => !char.IsControl(c) && c is not ('\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
            && !Reserved.Contains(segment.Split('.')[0].ToLowerInvariant()));
}

using System.Collections.Immutable;
using System.ComponentModel;
using Microsoft.Extensions.AI;
using StoryPoint.Commands;
using StoryPoint.Geometry;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rules;

namespace StoryPoint.AI;

public sealed record FrameInput(string ObjectId, double? X = null, double? Y = null, double? Width = null, double? Height = null, double? Rotation = null);

public sealed record RelationInput(string Type, string TargetObjectId);

public sealed record AnimationInput(
    string ObjectId,
    [property: Description("x, y, width, height, rotation or opacity")] string Property,
    double From, double To, double DurationMs, double DelayMs = 0,
    [property: Description("linear, ease-in, ease-out or ease-in-out")] string Easing = "ease-in-out");

public sealed record SequenceInput(
    [property: Description("enter, advance or command")] string Trigger,
    [property: Description("Steps run one after another; the animations of a step run together")] AnimationInput[][] Steps);

public sealed record PictureInput(
    string SlideId,
    [property: Description("What the picture shows: subject, setting, composition, mood")] string Prompt);

public sealed record PlacementInput(
    [property: Description("Role of the objects the placement concerns")] string Role,
    [property: Description("Left, as a fraction 0..1 of the slide width")] double? X = null,
    [property: Description("Top, as a fraction 0..1 of the slide height")] double? Y = null,
    double? Width = null, double? Height = null,
    [property: Description("Id of a text style (text, code) or shape style (shapes, lines, images)")] string? Style = null);

/// <summary>
/// The tools the model can call. Each one reads the draft or changes it through commands, the same ones the editor
/// uses. None of them can read files, reach the network or run code.
/// </summary>
public sealed class StoryTools(AssistantDraft draft, AssistantContext context, IReadOnlyList<string> fonts, Action<string>? progress = null,
    bool canDraw = false)
{
    private Story Story => draft.Current;

    public IReadOnlyList<AITool> All()
    {
        AITool Tool(Delegate method, string name) => AIFunctionFactory.Create(method, new AIFunctionFactoryOptions { Name = name });
        AITool[] drawing = canDraw ? [Tool(RequestPictures, "request_pictures")] : [];
        return
        [
            .. drawing,
            Tool(GetOverview, "get_overview"), Tool(GetSlide, "get_slide"), Tool(FindObjects, "find_objects"),
            Tool(GetStyles, "get_styles_and_rules"), Tool(GetPageLayout, "get_page_layout"),
            Tool(AddSlide, "add_slide"), Tool(UpdateSlide, "update_slide"), Tool(ResizeSlide, "resize_slide"),
            Tool(DuplicateSlide, "duplicate_slide"), Tool(DeleteSlides, "delete_slides"), Tool(MoveSlides, "move_slides"),
            Tool(AddSection, "add_section"), Tool(UpdateSection, "update_section"), Tool(DeleteSection, "delete_section"),
            Tool(AddText, "add_text"), Tool(AddShape, "add_shape"), Tool(AddLine, "add_line"), Tool(AddCode, "add_code"),
            Tool(SetFrames, "set_frames"), Tool(SetText, "set_text"), Tool(FormatObjects, "format_objects"), Tool(SetCode, "set_code"),
            Tool(DeleteObjects, "delete_objects"), Tool(ArrangeObjects, "arrange_objects"),
            Tool(SetMeaning, "set_meaning"), Tool(SetSlideTexts, "set_slide_description_and_notes"),
            Tool(SaveRule, "save_rule"), Tool(ApplyRules, "apply_rules"), Tool(DeleteRule, "delete_rule"),
            Tool(PutColor, "put_palette_color"), Tool(PutTextStyle, "put_text_style"), Tool(PutShapeStyle, "put_shape_style"),
            Tool(SetAnimations, "set_slide_animations"), Tool(SetTransition, "set_slide_transition"), Tool(SetContinuity, "set_continuity"),
            Tool(PutScript, "put_script"), Tool(DeleteScript, "delete_script"), Tool(SetRunAction, "set_code_run_action"), Tool(OfferRun, "offer_script_run"), Tool(ScriptHelp, "get_script_api"), Tool(OfferPowerPoint, "offer_powerpoint_export"),
            Tool(SetPage, "set_page_layout"), Tool(PlaceSlides, "place_slides_on_pages"), Tool(RequestPdf, "offer_pdf_export"),
        ];
    }

    private string Read(string what, Func<object> read)
    {
        progress?.Invoke(what);
        return AssistantDraft.Reply(read());
    }

    private string Change(string action, Func<Story, IEnumerable<ICommand>> build, Func<object>? result = null)
    {
        progress?.Invoke(action);
        return draft.Change(action, build, result);
    }

    private Slide SlideOf(Story story, string id) => story.FindSlide(id) ?? throw new CommandException($"There is no slide '{id}'.");

    private VisualObject ObjectOf(Story story, string id) =>
        story.FindObject(id)?.Object ?? throw new CommandException($"There is no object '{id}'.");

    private static T Parse<T>(string value, string what) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var result) && Enum.IsDefined(result)
            ? result
            : throw new CommandException($"'{value}' is not a valid {what}; use one of {string.Join(", ", Enum.GetNames<T>()).ToLowerInvariant()}.");

    // ───── reading ─────

    [Description("Title, sections and slides of the document.")]
    private string GetOverview() => Read("Reading the document", () => Views.Overview(Story));

    [Description("Everything on one slide: size, description, notes and objects with their positions and contents.")]
    private string GetSlide(string slideId) => Story.FindSlide(slideId) is { } slide
        ? Read($"Reading '{slide.Title}'", () => Views.Slide(Story, slide))
        : AssistantDraft.Error($"There is no slide '{slideId}'.");

    [Description("Searches objects. All the criteria given must match.")]
    private string FindObjects(string? role = null, string? type = null, string? language = null, string? tag = null,
        string? text = null, string? slideId = null, string? sectionId = null) =>
        Read("Searching", () => new ObjectQuery { Role = role, Type = type, Language = language, Tag = tag, Text = text, SlideId = slideId, SectionId = sectionId }
            .Run(Story).Take(200).Select(m => new { slideId = m.Slide.Id, slideTitle = m.Slide.Title, @object = Views.Object(m.Object) }));

    [Description("Fonts, palette, shared styles and saved rules.")]
    private string GetStyles() => Read("Reading styles and rules", () => Views.Styles(Story, fonts));

    [Description("Page format, margins, composition settings, which slides fall on which page, and warnings.")]
    private string GetPageLayout() => Read("Reading the page layout", () => Views.Page(Story));

    // ───── slides and sections ─────

    [Description("Adds an empty slide. Sizes are in slide units: landscape 960x540, square 720x720, portrait 540x960, tall 360x960.")]
    private string AddSlide(string title, double? width = null, double? height = null,
        [Description("Insert after this slide; default: after the current one")] string? afterSlideId = null,
        [Description("Put it at the end of this section instead")] string? sectionId = null)
    {
        var id = Ids.New("slide");
        return Change($"Add slide '{title}'", story =>
        {
            var size = story.Metadata.DefaultSlideSize;
            var slide = new Slide { Id = id, Title = title, Size = new Size(width ?? size.Width, height ?? size.Height) };
            if (sectionId is not null) return [new AddSlide(slide), new MoveSlides([id], sectionId)];
            var after = afterSlideId ?? (context.CurrentSlideId is { } current && story.FindSlide(current) is not null ? current : null);
            return [new AddSlide(slide) { AfterSlideId = after }];
        }, () => new { ok = true, slideId = id });
    }

    [Description("Changes the title or the background color of a slide.")]
    private string UpdateSlide(string slideId, string? title = null, [Description("#RRGGBB or palette:id")] string? backgroundColor = null) =>
        Change("Update slide", story =>
        {
            var slide = SlideOf(story, slideId);
            var background = backgroundColor is null ? slide.Background : (slide.Background ?? new SlideBackground()) with { Color = backgroundColor };
            return [new SetSlideProperties(slideId, title ?? slide.Title, background, slide.Border)];
        });

    [Description("Changes the size of a slide. content 'scale' scales and centres the objects; 'keep' leaves them as they are, for you to rearrange.")]
    private string ResizeSlide(string slideId, double width, double height, string content = "scale") =>
        Change("Resize slide", _ => [new ResizeSlide(slideId, new Size(width, height), Parse<ResizeMode>(content, "content mode"))]);

    [Description("Copies a slide with its objects and inserts the copy after it.")]
    private string DuplicateSlide(string slideId)
    {
        Slide? copy = null;
        return Change("Duplicate slide", story =>
        {
            copy = Cloner.Slide(SlideOf(story, slideId));
            return [new AddSlide(copy) { AfterSlideId = slideId }];
        }, () => new { ok = true, slideId = copy!.Id, objectIds = copy.Objects.Select(o => o.Id) });
    }

    [Description("Deletes slides with their content.")]
    private string DeleteSlides(string[] slideIds) => Change($"Delete {slideIds.Length} slide(s)", _ => [new DeleteSlides([.. slideIds])]);

    [Description("Moves slides into a section, before another slide of that section or at its end.")]
    private string MoveSlides(string[] slideIds, string sectionId, string? beforeSlideId = null) =>
        Change("Move slides", _ => [new MoveSlides([.. slideIds], sectionId) { BeforeSlideId = beforeSlideId }]);

    [Description("Adds an empty section after another one, or at the end.")]
    private string AddSection(string name, string? afterSectionId = null)
    {
        var id = Ids.New("section");
        return Change($"Add section '{name}'", _ => [new AddSection(id, name) { AfterSectionId = afterSectionId }], () => new { ok = true, sectionId = id });
    }

    [Description("Renames a section or sets its effect on the page layout (none, row, page).")]
    private string UpdateSection(string sectionId, string? name = null, string? breakBefore = null) =>
        Change("Update section", _ =>
            [new SetSection(sectionId) { Name = name, BreakBefore = breakBefore is null ? null : Parse<BreakKind>(breakBefore, "break") }]);

    [Description("Deletes a section; the document keeps at least one.")]
    private string DeleteSection(string sectionId, [Description("true keeps the slides in the neighbouring section")] bool keepSlides) =>
        Change("Delete section", _ => [new DeleteSection(sectionId, keepSlides)]);

    // ───── objects ─────

    private string Add(string action, string slideId, VisualObject item) =>
        Change(action, _ => [new AddObjects(slideId, [item])], () => Placed(slideId, item.Id));

    /// <summary>Tells the model about the mistakes it cannot see: objects outside the slide and text that does not fit.</summary>
    private object Placed(string slideId, string objectId)
    {
        var slide = Story.FindSlide(slideId)!;
        var item = slide.FindObject(objectId)!;
        var bounds = Shapes.Bounds(item);
        var outside = bounds.X < -0.5 || bounds.Y < -0.5 || bounds.Right > slide.Size.Width + 0.5 || bounds.Bottom > slide.Size.Height + 0.5;
        return new
        {
            ok = true, objectId,
            warning = outside ? "The object reaches outside the slide."
                : item is TextObject text && draft.Overflows(text) == true ? "The text does not fit in its box: enlarge the box or reduce the size."
                : null,
        };
    }

    private static Semantics? Meaning(string? role) => role is null ? null : new Semantics { Role = role };

    private static RichText Rich(string text, string? list)
    {
        var rich = RichText.Plain(text);
        if (list is null) return rich;
        var kind = Parse<ListKind>(list, "list");
        return rich with { Paragraphs = [.. rich.Paragraphs.Select(p => p with { List = kind == ListKind.None ? null : kind })] };
    }

    [Description("Adds a text box. Coordinates and font size are in slide units. Use line feeds to separate paragraphs.")]
    private string AddText(string slideId, string text, double x, double y, double width, double height,
        [Description("Shared text style id, for example title, body, caption")] string? style = null,
        [Description("Meaning: title, subtitle, body, caption, explanation, or another word")] string? role = null,
        double? fontSize = null, string? color = null, bool? bold = null,
        [Description("left, center, right or justify")] string? align = null,
        [Description("none, bullet or number")] string? list = null,
        [Description("top, middle or bottom")] string? verticalAlign = null)
    {
        var id = Ids.New("obj");
        progress?.Invoke("Add text");
        try
        {
            var body = Rich(text, list);
            if (align is not null)
            {
                var value = Parse<TextAlign>(align, "alignment");
                body = body with { Paragraphs = [.. body.Paragraphs.Select(p => p with { Align = value })] };
            }
            return Add("Add text", slideId, new TextObject
            {
                Id = id, Frame = new Rect(x, y, width, height), Body = body,
                Style = style ?? (Story.Styles.TextStyle("body") is not null ? "body" : null),
                Props = new TextProps { Size = fontSize, Color = color, Bold = bold },
                VerticalAlign = verticalAlign is null ? VerticalAlign.Top : Parse<VerticalAlign>(verticalAlign, "vertical alignment"),
                Semantics = Meaning(role),
            });
        }
        catch (CommandException e)
        {
            return AssistantDraft.Error(e.Message);
        }
    }

    [Description("Adds a shape: rect, roundRect, ellipse, triangle or diamond. Colors are #RRGGBB, #RRGGBBAA or palette:id.")]
    private string AddShape(string slideId, string geometry, double x, double y, double width, double height,
        string? fill = null, string? stroke = null, double? strokeWidth = null, string? style = null, string? role = null)
    {
        var paint = new Paint { Fill = fill ?? (style is null && stroke is null ? "#0B6E99" : null), Stroke = stroke, StrokeWidth = strokeWidth };
        return Add($"Add {geometry}", slideId, new ShapeObject
        {
            Id = Ids.New("obj"), Frame = new Rect(x, y, width, height), Geometry = geometry, Paint = paint, Style = style, Semantics = Meaning(role),
        });
    }

    [Description("Adds a straight line from (x1,y1) to (x2,y2), optionally with an arrow head at the end.")]
    private string AddLine(string slideId, double x1, double y1, double x2, double y2, bool arrow = false, string? color = null, double? strokeWidth = null) =>
        Add(arrow ? "Add arrow" : "Add line", slideId, new LineObject
        {
            Id = Ids.New("obj"), Frame = new Rect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1)),
            FlipX = x2 < x1, FlipY = y2 < y1, EndCap = arrow ? "arrow" : "none",
            Paint = new Paint { Stroke = color ?? "#1B1F24", StrokeWidth = strokeWidth ?? 3 },
        });

    [Description("Adds a block of source code shown with syntax colors. Showing code never runs it.")]
    private string AddCode(string slideId, string language, string source, double x, double y, double width, double height,
        double? fontSize = null, bool lineNumbers = true, [Description("light or dark")] string theme = "light", string? role = "code-example") =>
        Add("Add code", slideId, new CodeObject
        {
            Id = Ids.New("obj"), Frame = new Rect(x, y, width, height), Language = language, Source = source.ReplaceLineEndings("\n"),
            LineNumbers = lineNumbers, Theme = theme, Props = new TextProps { Size = fontSize }, Semantics = Meaning(role),
        });

    [Description("Moves, resizes or rotates objects. Values left out stay as they are.")]
    private string SetFrames(FrameInput[] changes) => Change($"Move or resize {changes.Length} object(s)", story =>
        [new SetFrames([.. changes.Select(c =>
        {
            var o = ObjectOf(story, c.ObjectId);
            var f = o.Frame;
            return new FrameChange(c.ObjectId, new Rect(c.X ?? f.X, c.Y ?? f.Y, c.Width ?? f.Width, c.Height ?? f.Height), c.Rotation ?? o.Rotation);
        })])]);

    [Description("Replaces the text of a text box, keeping the formatting of its first characters.")]
    private string SetText(string objectId, string text, [Description("none, bullet or number")] string? list = null) =>
        Change("Change text", story =>
        {
            var old = ObjectOf(story, objectId) as TextObject ?? throw new CommandException($"'{objectId}' is not a text box.");
            var paragraph = old.Body.Paragraphs.FirstOrDefault() ?? new Paragraph();
            var props = paragraph.Runs.FirstOrDefault()?.Props ?? TextProps.None;
            var body = Rich(text, list);
            return [new SetText(objectId, body with
            {
                Paragraphs = [.. body.Paragraphs.Select(p => paragraph with
                {
                    List = list is null ? paragraph.List : p.List,
                    Runs = [.. p.Runs.Select(r => r with { Props = props })],
                })],
            })];
        });

    [Description("Changes the look of objects. Only the values given are changed. A style replaces the local formatting.")]
    private string FormatObjects(string[] objectIds, string? style = null, string? font = null, double? fontSize = null,
        string? color = null, bool? bold = null, bool? italic = null, string? align = null, string? verticalAlign = null,
        string? fill = null, string? stroke = null, double? strokeWidth = null, double? opacity = null) =>
        Change($"Format {objectIds.Length} object(s)", story =>
        {
            var ids = objectIds.ToImmutableArray();
            var commands = new List<ICommand>();
            if (style is not null) commands.Add(new UseStyle(ids, style));
            var props = new TextProps { Font = font, Size = fontSize, Color = color, Bold = bold, Italic = italic };
            if (props != TextProps.None) commands.Add(new FormatText(ids, props));
            if (align is not null || verticalAlign is not null)
                commands.Add(new FormatParagraphs(ids)
                {
                    Align = align is null ? null : Parse<TextAlign>(align, "alignment"),
                    VerticalAlign = verticalAlign is null ? null : Parse<VerticalAlign>(verticalAlign, "vertical alignment"),
                });
            var paint = new Paint { Fill = fill, Stroke = stroke, StrokeWidth = strokeWidth };
            if (paint != Paint.None || opacity is not null)
                commands.Add(new SetAppearance(ids) { Paint = paint == Paint.None ? null : paint, Opacity = opacity });
            return commands.Count > 0 ? commands : throw new CommandException("Nothing to change was given.");
        });

    [Description("Changes a code block. Values left out stay as they are.")]
    private string SetCode(string objectId, string? source = null, string? language = null, bool? lineNumbers = null,
        [Description("Lines to emphasise, such as 2,5-7; empty to remove")] string? highlight = null,
        [Description("clip, wrap or shrink")] string? overflow = null, string? theme = null) =>
        Change("Change code", story =>
        {
            var old = ObjectOf(story, objectId) as CodeObject ?? throw new CommandException($"'{objectId}' is not a code block.");
            if (source is null && old.Source is null) throw new CommandException("This code is kept in a file; give the source to replace it.");
            return [new SetCode(objectId, language ?? old.Language, source ?? old.Source!)
            {
                LineNumbers = lineNumbers ?? old.LineNumbers, Highlight = highlight ?? old.Highlight, Theme = theme ?? old.Theme,
                Overflow = overflow is null ? old.Overflow : Parse<CodeOverflow>(overflow, "overflow"),
            }];
        });

    [Description("Deletes objects; relations and animations pointing to them are removed.")]
    private string DeleteObjects(string[] objectIds) => Change($"Delete {objectIds.Length} object(s)", _ => [new DeleteObjects([.. objectIds])]);

    [Description("Arranges objects of one slide: front, back, forward, backward, left, center, right, top, middle, bottom, "
        + "distributeHorizontally, distributeVertically, group, ungroup. One object aligns to the slide, several to each other.")]
    private string ArrangeObjects(string[] objectIds, string action)
    {
        var group = Ids.New("obj");
        return Change($"Arrange: {action}", _ =>
        {
            var ids = objectIds.ToImmutableArray();
            if (Enum.TryParse<ZMove>(action, true, out var order)) return [new Reorder(ids, order)];
            if (Enum.TryParse<AlignMode>(action, true, out var align)) return [new AlignObjects(ids, align)];
            return action.ToLowerInvariant() switch
            {
                "distributehorizontally" => [new DistributeObjects(ids, DistributeAxis.Horizontal)],
                "distributevertically" => [new DistributeObjects(ids, DistributeAxis.Vertical)],
                "group" => [new GroupObjects(ids, group)],
                "ungroup" => ids.Select(id => (ICommand)new Ungroup(id)),
                _ => throw new CommandException($"'{action}' is not a known action."),
            };
        }, () => action.Equals("group", StringComparison.OrdinalIgnoreCase) ? new { ok = true, groupId = group } : new { ok = true });
    }

    [Description("Says what an object means. Values left out stay as they are; relations and tags replace the existing ones.")]
    private string SetMeaning(string objectId, string? role = null, string? description = null, string[]? tags = null,
        RelationInput[]? relations = null, int? level = null) =>
        Change("Set meaning", story =>
        {
            var old = ObjectOf(story, objectId).Semantics ?? new Semantics();
            return [new SetSemantics(objectId, old with
            {
                Role = role ?? old.Role, Description = description ?? old.Description, Level = level ?? old.Level,
                Tags = tags is null ? old.Tags : [.. tags],
                Relations = relations is null ? old.Relations : [.. relations.Select(r => new Relation(r.Type, r.TargetObjectId))],
            })];
        });

    [Description("Sets the description (what the slide should show) and the notes of a slide. Plain text; lines starting with '- ' become bullets. A value left out stays as it is; an empty text removes it.")]
    private string SetSlideTexts(string slideId, string? description = null, string? notes = null) =>
        Change("Set description and notes", story =>
        {
            var slide = SlideOf(story, slideId);
            static RichText? Convert(string? text, RichText? old)
            {
                if (text is null) return old;
                var rich = RichText.Plain(text);
                return rich.IsEmpty ? null : rich with
                {
                    Paragraphs = [.. rich.Paragraphs.Select(p => p.PlainText.StartsWith("- ", StringComparison.Ordinal)
                        ? p with { List = ListKind.Bullet, Runs = [p.Runs[0] with { Text = p.Runs[0].Text[2..] }] } : p)],
                };
            }
            return [new SetSlideTexts(slideId, Convert(description, slide.Description), Convert(notes, slide.Notes))];
        });

    // ───── rules and styles ─────

    [Description("Creates or replaces a rule that places and styles objects by role. Keep the user's words in instruction. Saving does not apply it.")]
    private string SaveRule(string instruction, PlacementInput[] placements,
        [Description("Omit to create a new rule")] string? ruleId = null,
        [Description("document, section or slide")] string scope = "document", string? targetId = null,
        [Description("Apply only to slides that contain an object with this role")] string? whenSlideHasRole = null, bool enabled = true)
    {
        var id = ruleId ?? Ids.New("rule");
        return Change("Save rule", _ =>
        [
            new PutRule(new Rule
            {
                Id = id, Scope = Parse<RuleScope>(scope, "scope"), Target = targetId, Enabled = enabled, Prompt = instruction,
                WhenSlideHasRole = whenSlideHasRole,
                Apply = [.. placements.Select(p => new RulePlacement { Role = p.Role, X = p.X, Y = p.Y, Width = p.Width, Height = p.Height, Style = p.Style })],
            }),
        ], () => new { ok = true, ruleId = id });
    }

    [Description("Applies saved rules to the objects. Without ids, all enabled rules.")]
    private string ApplyRules(string[]? ruleIds = null)
    {
        RulePlan? plan = null;
        return Change("Apply rules", story =>
        {
            plan = RuleEvaluator.Plan(story, ruleIds);
            return plan.Commands;
        }, () => new { ok = true, changedObjects = plan!.Objects, notes = plan.Notes });
    }

    [Description("Deletes a saved rule. The objects keep their current look.")]
    private string DeleteRule(string ruleId) => Change("Delete rule", _ => [new DeleteRule(ruleId)]);

    [Description("Adds or changes a palette color, used as palette:colorId.")]
    private string PutColor(string colorId, [Description("#RRGGBB")] string value) =>
        Change($"Palette color '{colorId}'", _ => [new PutColor(new NamedColor(colorId, value))]);

    [Description("Creates or changes a shared text style. Values left out stay as they are.")]
    private string PutTextStyle(string styleId, string? font = null, double? size = null, bool? bold = null, bool? italic = null, string? color = null) =>
        Change($"Text style '{styleId}'", story =>
        {
            var old = story.Styles.TextStyle(styleId)?.Props ?? TextProps.None;
            return [new PutTextStyle(new TextStyle(styleId, old.With(new TextProps { Font = font, Size = size, Bold = bold, Italic = italic, Color = color })))];
        });

    [Description("Creates or changes a shared shape style, or a slide border style when border is true.")]
    private string PutShapeStyle(string styleId, string? fill = null, string? stroke = null, double? strokeWidth = null,
        double? cornerRadius = null, bool border = false) =>
        Change($"Style '{styleId}'", story =>
        {
            var list = border ? story.Styles.SlideBorders : story.Styles.Shapes;
            var paint = (list.FirstOrDefault(s => s.Id == styleId)?.Paint ?? Paint.None)
                .With(new Paint { Fill = fill, Stroke = stroke, StrokeWidth = strokeWidth, CornerRadius = cornerRadius });
            var style = new ShapeStyle(styleId, paint);
            return border ? [new PutSlideBorderStyle(style)] : [new PutShapeStyle(style)];
        });

    // ───── animations and scripts ─────

    [Description("Replaces the animations of a slide. Properties are those of the object frame in slide units, degrees, or opacity 0..1. An empty list removes them.")]
    private string SetAnimations(string slideId, SequenceInput[] sequences) => Change("Set animations", _ =>
        [new SetTimeline(slideId, [.. sequences.Select(q => new AnimationSequence
        {
            Id = Ids.New("seq"), Trigger = Parse<SequenceTrigger>(q.Trigger, "trigger"),
            Steps = [.. q.Steps.Select(step => new AnimationStep
            {
                Animations = [.. step.Select(a => new Animate
                {
                    Target = a.ObjectId, Property = Parse<AnimatedProperty>(a.Property, "property"), DurationMs = a.DurationMs,
                    DelayMs = a.DelayMs, Easing = a.Easing, Keys = [new Keyframe(0, a.From), new Keyframe(1, a.To)],
                })],
            })],
        })])]);

    [Description("How a slide is entered: kind 'continuity' moves objects with the same continuity name from the previous slide; 'none' removes it. staticState is what the PDF shows: initial or final.")]
    private string SetTransition(string slideId, string kind = "continuity", double durationMs = 600, string? staticState = null) =>
        Change("Set transition", story =>
        {
            var slide = SlideOf(story, slideId);
            var transition = kind.Equals("none", StringComparison.OrdinalIgnoreCase) ? null
                : new Transition { Kind = kind, DurationMs = durationMs, Easing = "ease-in-out" };
            return [new SetSlidePlayback(slideId, transition, staticState ?? slide.StaticState)];
        });

    [Description("Gives objects on consecutive slides the same continuity name, so that a transition moves one into the other.")]
    private string SetContinuity(string[] objectIds, string name) =>
        Change("Set continuity", _ => objectIds.Select(id => (ICommand)new SetContinuity(id, name.Length == 0 ? null : name)));

    [Description("Offers the person a button to export the document as a PowerPoint file; they choose the options.")]
    private string OfferPowerPoint()
    {
        progress?.Invoke("Offer a PowerPoint export");
        draft.PowerPointRequested = true;
        return AssistantDraft.Reply(new { ok = true, note = "The person must choose the options and press Export. Conversion can lose features." });
    }

    [Description("What a script can use: the members of `story`, of its slides and of their objects.")]
    private string ScriptHelp() => AssistantDraft.Reply(new { api = Scripting.ScriptApiHelp.Text });

    [Description("Creates or replaces a script of the document. Storing it does not run it.")]
    private string PutScript(string scriptId, [Description("csharp or pysharp")] string language, string source) =>
        Change($"Script '{scriptId}'", _ => [new PutScript(new Script { Id = scriptId, Language = language, Source = source.ReplaceLineEndings("\n") })]);

    [Description("Deletes a script of the document.")]
    private string DeleteScript(string scriptId) => Change("Delete script", _ => [new DeleteScript(scriptId)]);

    [Description("Lets a code block be run: its own source, or a script of the document. outputObjectId names the text box that receives what is printed.")]
    private string SetRunAction(string objectId, string? scriptId = null, string? outputObjectId = null, bool remove = false) =>
        Change("Set run action", _ => [new SetRunAction(objectId, remove ? null : new RunAction { Script = scriptId, Output = outputObjectId })]);

    [Description("Offers the person a button to run a script (give its id) or a runnable code block (give the object id). You cannot run it yourself.")]
    private string OfferRun(string id)
    {
        progress?.Invoke("Offer to run a script");
        if (Story.Scripts.All(s => s.Id != id) && Story.FindObject(id)?.Object is not CodeObject { Run: not null })
            return AssistantDraft.Error($"'{id}' is neither a script nor a code block that can be run.");
        draft.RunRequested = id;
        return AssistantDraft.Reply(new { ok = true, note = "The person must press the button and approve the code." });
    }

    // ───── pictures ─────

    private const int MaxPictures = 40, MaxPrompt = 4000;

    [Description("Proposes pictures for slides. The person sees the descriptions and presses a button to draw them; each picture is placed behind the objects of its slide. Calling again for a slide replaces its proposal.")]
    private string RequestPictures(
        PictureInput[] pictures,
        [Description("Style and recurring characters, applied to every picture of this call")] string style = "")
    {
        progress?.Invoke("Prepare pictures");
        if (pictures.Length == 0) return AssistantDraft.Error("Give at least one picture.");
        var prepared = new List<PictureRequest>();
        foreach (var picture in pictures)
        {
            if (Story.FindSlide(picture.SlideId) is null) return AssistantDraft.Error($"There is no slide '{picture.SlideId}'.");
            if (string.IsNullOrWhiteSpace(picture.Prompt)) return AssistantDraft.Error("Every picture needs a description.");
            var prompt = string.IsNullOrWhiteSpace(style) ? picture.Prompt.Trim() : picture.Prompt.Trim() + "\n\nStyle: " + style.Trim();
            if (prompt.Length > MaxPrompt) return AssistantDraft.Error($"A description with its style may have at most {MaxPrompt} characters.");
            prepared.Add(new PictureRequest(picture.SlideId, prompt));
        }
        var replaced = prepared.Select(p => p.SlideId).ToHashSet(StringComparer.Ordinal);
        if (draft.Pictures.Count(p => !replaced.Contains(p.SlideId)) + replaced.Count > MaxPictures)
            return AssistantDraft.Error($"At most {MaxPictures} pictures can be proposed at a time.");
        draft.Pictures.RemoveAll(p => replaced.Contains(p.SlideId));
        draft.Pictures.AddRange(prepared.GroupBy(p => p.SlideId).Select(g => g.Last()));
        return AssistantDraft.Reply(new { ok = true, proposed = draft.Pictures.Count, note = "The person must press the button to draw them." });
    }

    // ───── pages ─────

    private static double Points(double mm) => Math.Round(mm * PageSizes.PointsPerMillimetre, 3);

    [Description("Page and composition settings; lengths in millimetres. Values left out stay as they are.")]
    private string SetPage([Description("A3, A4, A5 or custom")] string? format = null, [Description("portrait or landscape")] string? orientation = null,
        double? widthMm = null, double? heightMm = null, double? marginsMm = null, double? marginTopMm = null, double? marginRightMm = null,
        double? marginBottomMm = null, double? marginLeftMm = null, double? gapMm = null, [Description("flow or grid")] string? mode = null,
        int? rows = null, int? columns = null, double? defaultSlideWidthMm = null,
        [Description("left, center, right or justify (flow rows)")] string? alignRows = null) =>
        Change("Page layout", story =>
        {
            var layout = story.Layout;
            var page = layout.Page;
            if (format is not null) page = PageSizes.WithFormat(page, Parse<PageFormat>(format, "format"));
            if (widthMm is not null || heightMm is not null)
                page = page with { Format = PageFormat.Custom, Size = new Size(widthMm is { } w ? Points(w) : page.Size.Width, heightMm is { } h ? Points(h) : page.Size.Height) };
            if (orientation is not null)
                page = PageSizes.WithOrientation(page, orientation.Equals("landscape", StringComparison.OrdinalIgnoreCase));
            double Margin(double current) => marginsMm is { } all ? Points(all) : current;
            page = page with
            {
                MarginTop = marginTopMm is { } t ? Points(t) : Margin(page.MarginTop),
                MarginRight = marginRightMm is { } r ? Points(r) : Margin(page.MarginRight),
                MarginBottom = marginBottomMm is { } b ? Points(b) : Margin(page.MarginBottom),
                MarginLeft = marginLeftMm is { } l ? Points(l) : Margin(page.MarginLeft),
                GapX = gapMm is { } gx ? Points(gx) : page.GapX,
                GapY = gapMm is { } gy ? Points(gy) : page.GapY,
            };
            return [new SetPageLayout(layout with
            {
                Page = page,
                Mode = mode is null ? layout.Mode : Parse<LayoutMode>(mode, "mode"),
                Rows = rows ?? layout.Rows,
                Columns = columns ?? layout.Columns,
                DefaultSlideWidth = defaultSlideWidthMm is { } d ? Points(d) : layout.DefaultSlideWidth,
                AlignX = alignRows is null ? layout.AlignX : Parse<TextAlign>(alignRows, "alignment"),
            })];
        }, () => Views.Page(Story));

    [Description("Size on the page, break before, or border of slides in the page layout.")]
    private string PlaceSlides(string[] slideIds, double? widthMm = null, bool defaultWidth = false,
        [Description("none, row or page")] string? breakBefore = null,
        [Description("Id of a slide border style; 'none' removes the border")] string? borderStyle = null) =>
        Change($"Place {slideIds.Length} slide(s)", _ =>
        {
            var ids = slideIds.ToImmutableArray();
            var commands = new List<ICommand>();
            if (widthMm is not null || defaultWidth || breakBefore is not null)
                commands.Add(new ChangePlacements(ids)
                {
                    SetWidth = widthMm is not null || defaultWidth, Width = widthMm is { } w ? Points(w) : null,
                    BreakBefore = breakBefore is null ? null : Parse<BreakKind>(breakBefore, "break"),
                });
            if (borderStyle is not null)
                commands.Add(new SetSlideBorder(ids, borderStyle.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : new SlideBorder { Style = borderStyle }));
            return commands.Count > 0 ? commands : throw new CommandException("Nothing to change was given.");
        }, () => Views.Page(Story));

    [Description("Offers the user a button to download the document as a PDF with the current page layout. Set the layout first.")]
    private string RequestPdf()
    {
        progress?.Invoke("Offer the PDF");
        var composed = PageLayoutEngine.Layout(Story);
        if (composed.Pages.IsEmpty) return AssistantDraft.Error("There is no page to export.");
        draft.PdfRequested = true;
        return AssistantDraft.Reply(new { ok = true, pages = composed.Pages.Length, note = "The user must press the button to get the file." });
    }
}

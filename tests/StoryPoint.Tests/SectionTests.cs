using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Model;
using StoryPoint.Rules;
using StoryPoint.UI;

namespace StoryPoint.Tests;

public class SectionTests
{
    /// <summary>Sections A (a1 a2), B (b1 b2), C (empty).</summary>
    private static EditorController ThreeSections()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        var first = editor.Session.Story.Sections[0].Id;
        var original = editor.Slide.Id;
        Assert.True(editor.Execute("setup",
            new SetSection(first) { Name = "A" },
            new AddSection("B", "B"), new AddSection("C", "C"),
            new AddSlide(new Slide { Id = "a1", Title = "a1" }) { AfterSlideId = original },
            new AddSlide(new Slide { Id = "a2", Title = "a2" }) { AfterSlideId = "a1" },
            new DeleteSlides([original]),
            new AddSlide(new Slide { Id = "b1", Title = "b1" }), new MoveSlides(["b1"], "B"),
            new AddSlide(new Slide { Id = "b2", Title = "b2" }), new MoveSlides(["b2"], "B")));
        return editor;
    }

    private static string Layout(EditorController editor) => string.Join(" ",
        editor.Session.Story.Sections.Select(s => s.Name + ":" + string.Join(",", s.Slides.Select(x => x.Title))));

    [Fact]
    public void Slides_move_within_and_across_sections_keeping_their_order()
    {
        var editor = ThreeSections();
        Assert.Equal("A:a1,a2 B:b1,b2 C:", Layout(editor));
        editor.ShowSections();

        editor.ClickSlide("b2", false, false);
        editor.ClickSlide("a1", true, false);
        editor.DropSlides("C", null);
        Assert.Equal("A:a2 B:b1 C:a1,b2", Layout(editor));

        editor.Undo();
        Assert.Equal("A:a1,a2 B:b1,b2 C:", Layout(editor));
        editor.ClickSlide("b2", false, false);
        editor.DropSlides(editor.Session.Story.Sections[0].Id, "a2");
        Assert.Equal("A:a1,b2,a2 B:b1 C:", Layout(editor));
    }

    [Theory]
    [InlineData("a1", "A:a1,a2")]
    [InlineData("a2", "A:a1,a2")]
    [InlineData(null, "A:a2,a1")]
    public void Dropping_on_itself_or_at_the_end(string? before, string expected)
    {
        var editor = ThreeSections();
        var version = editor.Session.Version;
        editor.ClickSlide("a1", false, false);

        editor.DropSlides(editor.Session.Story.Sections[0].Id, before);

        Assert.StartsWith(expected, Layout(editor));
        // A drop that changes nothing adds no undo step.
        Assert.Equal(before is null ? version + 1 : version, editor.Session.Version);
    }

    [Fact]
    public void Dropping_on_the_right_half_inserts_after()
    {
        var editor = ThreeSections();
        editor.ClickSlide("a1", false, false);

        editor.DropSlidesAfter("B", "b1");

        Assert.Equal("A:a2 B:b1,a1,b2 C:", Layout(editor));
    }

    [Fact]
    public void Shift_click_selects_a_range_and_dragging_an_unselected_slide_selects_it()
    {
        var editor = ThreeSections();
        editor.ShowSections();
        editor.ClickSlide("a2", false, false);
        editor.ClickSlide("b2", false, true);
        Assert.Equal(["a2", "b1", "b2"], editor.SlideSelection.Order());

        editor.StartDrag("a1");
        Assert.Equal(["a1"], editor.SlideSelection);
    }

    [Fact]
    public void Duplicating_places_copies_after_the_last_selected_with_their_placement()
    {
        var editor = ThreeSections();
        editor.Execute("place", new PutPlacement(new Placement { Slide = "a1", Width = 100, BreakBefore = BreakKind.Page }));
        editor.ShowSections();
        editor.ClickSlide("a1", false, false);
        editor.ClickSlide("a2", true, false);

        editor.DuplicateSelectedSlides();

        Assert.Equal("A:a1,a2,a1,a2 B:b1,b2 C:", Layout(editor));
        Assert.Equal(2, editor.Session.Story.Layout.Placements.Length);
        Assert.Equal(2, editor.SlideSelection.Count);
        editor.Undo();
        Assert.Equal("A:a1,a2 B:b1,b2 C:", Layout(editor));
    }

    [Fact]
    public void Deleting_slides_selects_what_follows()
    {
        var editor = ThreeSections();
        editor.ShowSections();
        editor.ClickSlide("a2", false, false);
        editor.ClickSlide("b1", true, false);

        editor.Key(new KeyInfo("Delete", false, false));

        Assert.Equal("A:a1 B:b2 C:", Layout(editor));
        Assert.Equal(["b2"], editor.SlideSelection);
    }

    [Theory]
    [InlineData(true, "A:a1,a2,b1,b2 C:")]
    [InlineData(false, "A:a1,a2 C:")]
    public void Deleting_a_section_keeps_or_removes_its_slides(bool keep, string expected)
    {
        var editor = ThreeSections();
        editor.SaveRule(new Rule { Id = "r", Scope = RuleScope.Section, Target = "B" });

        editor.DeleteSection("B", keep);

        Assert.False(editor.MessageIsError, editor.Message);
        Assert.Equal(expected, Layout(editor));
        Assert.Empty(editor.Session.Story.Rules);
    }

    [Fact]
    public void Deleting_the_first_section_gives_its_slides_to_the_next_and_the_last_section_stays()
    {
        var editor = ThreeSections();
        editor.DeleteSection(editor.Session.Story.Sections[0].Id, keepSlides: true);
        Assert.Equal("B:a1,a2,b1,b2 C:", Layout(editor));

        editor.DeleteSection("C", keepSlides: false);
        editor.DeleteSection("B", keepSlides: false);
        Assert.True(editor.MessageIsError);
        Assert.Single(editor.Session.Story.Sections);
    }

    [Fact]
    public void Section_settings_are_stored_and_a_stale_batch_notices_them()
    {
        var editor = ThreeSections();
        var seen = editor.Session.Version;
        editor.RenameSection("B", "  Beta ");
        editor.CollapseSection("B", true);
        editor.SetSectionBreak("B", BreakKind.Page);
        editor.ShiftSection("B", -1);

        var section = editor.Session.Story.Sections[0];
        Assert.Equal(("Beta", true, BreakKind.Page), (section.Name, section.Collapsed, section.BreakBefore));
        var read = StoryYaml.Read(StoryYaml.Write(editor.Session.Story)).Story.Sections[0];
        Assert.Equal(("Beta", true, BreakKind.Page), (read.Name, read.Collapsed, read.BreakBefore));
        var stale = editor.Session.Execute(new CommandBatch("late", [new SetSection("B") { Name = "x" }], ChangeOrigin.Assistant, seen));
        Assert.False(stale.Success);
    }

    [Fact]
    public void Description_and_notes_are_stored_and_empty_ones_removed()
    {
        var editor = ThreeSections();

        editor.SetSlideTexts("a1", RichText.Plain("A calm picture"), RichText.Empty);
        var slide = editor.Session.Story.FindSlide("a1")!;
        Assert.True(EditorController.HasTexts(slide));
        Assert.Null(slide.Notes);
        Assert.Empty(slide.Objects);

        editor.SetSlideTexts("a1", RichText.Empty, RichText.Empty);
        Assert.False(EditorController.HasTexts(editor.Session.Story.FindSlide("a1")!));
    }
}

public class RuleTests
{
    private static DocumentSession Sample() => DocumentSession.Open(TestData.SampleFolder);

    private static void Run(DocumentSession session, params ICommand[] commands)
    {
        var outcome = session.Execute(CommandBatch.Of("test", commands));
        Assert.True(outcome.Success, outcome.Error);
    }

    [Theory]
    [InlineData("role", "title", 2)]
    [InlineData("role", "TITLE", 2)]
    [InlineData("type", "text", 4)]
    [InlineData("language", "csharp", 1)]
    [InlineData("tag", "CSharp", 1)]
    [InlineData("text", "result appears", 1)]
    [InlineData("slide", "sl-tall", 2)]
    [InlineData("section", "sec-intro", 7)]
    public void Objects_can_be_searched(string field, string value, int expected)
    {
        var query = field switch
        {
            "role" => new ObjectQuery { Role = value },
            "type" => new ObjectQuery { Type = value },
            "language" => new ObjectQuery { Language = value },
            "tag" => new ObjectQuery { Tag = value },
            "text" => new ObjectQuery { Text = value },
            "slide" => new ObjectQuery { SlideId = value },
            _ => new ObjectQuery { SectionId = value },
        };

        Assert.Equal(expected, query.Run(Sample().Story).Count());
    }

    [Fact]
    public void Criteria_combine() =>
        Assert.Single(new ObjectQuery { Role = "title", SectionId = "sec-panels" }.Run(Sample().Story));

    [Fact]
    public void A_rule_places_objects_in_proportion_to_each_slide_and_only_once()
    {
        var session = Sample();
        Run(session, new PutRule(new Rule
        {
            Id = "titles", Apply = [new RulePlacement { Role = "title", X = 0.1, Y = 0.05, Width = 0.8 }],
        }));
        var height = session.Story.FindObject("obj-title-2")!.Value.Object.Frame.Height;

        var plan = RuleEvaluator.Plan(session.Story, ["titles"]);
        Run(session, [.. plan.Commands]);

        Assert.Equal(2, plan.Objects);
        Assert.Equal(new Rect(96, 27, 768, 81), session.Story.FindObject("obj-title")!.Value.Object.Frame);
        Assert.Equal(new Rect(36, 48, 288, height), session.Story.FindObject("obj-title-2")!.Value.Object.Frame);
        Assert.Empty(RuleEvaluator.Plan(session.Story, ["titles"]).Commands);
    }

    [Fact]
    public void The_condition_limits_the_slides_and_styles_replace_local_values()
    {
        var session = Sample();
        Run(session, new FormatText(["obj-title", "obj-title-2"], new TextProps { Size = 12 }),
            new PutRule(new Rule
            {
                Id = "code", WhenSlideHasRole = "code-example",
                Apply = [new RulePlacement { Role = "title", Style = "ts-body" }],
            }));

        Run(session, [.. RuleEvaluator.Plan(session.Story, ["code"]).Commands]);

        var changed = (TextObject)session.Story.FindObject("obj-title")!.Value.Object;
        var untouched = (TextObject)session.Story.FindObject("obj-title-2")!.Value.Object;
        Assert.Equal(("ts-body", (double?)null), (changed.Style, changed.Props.Size));
        Assert.Equal(("ts-title", (double?)12), (untouched.Style, untouched.Props.Size));
        // The color given to one word is kept.
        Assert.Equal("palette:accent", changed.Body.Paragraphs[0].Runs[1].Props.Color);
    }

    [Fact]
    public void A_more_specific_rule_wins_and_problems_are_reported()
    {
        var session = Sample();
        Run(session,
            new PutRule(new Rule { Id = "slide", Scope = RuleScope.Slide, Target = "sl-tall", Apply = [new RulePlacement { Role = "title", X = 0.5 }] }),
            new PutRule(new Rule { Id = "all", Apply = [new RulePlacement { Role = "title", X = 0 }, new RulePlacement { Role = "caption", X = 0 }] }),
            new PutRule(new Rule { Id = "bad", Apply = [new RulePlacement { Role = "title", Style = "ss-card" }] }),
            new PutRule(new Rule { Id = "words", Prompt = "Make it nice" }),
            new PutRule(new Rule { Id = "off", Enabled = false, Apply = [new RulePlacement { Role = "title", Y = 0.9 }] }));

        var plan = RuleEvaluator.Plan(session.Story);
        Run(session, [.. plan.Commands]);

        Assert.Equal(180, session.Story.FindObject("obj-title-2")!.Value.Object.Frame.X);
        Assert.Equal(20, session.Story.FindObject("obj-title-2")!.Value.Object.Frame.Y);
        Assert.Contains(plan.Notes, n => n.Contains("Make it nice"));
        Assert.Contains(plan.Notes, n => n.Contains("cannot be used"));
        Assert.Contains(plan.Notes, n => n.Contains("inside groups"));
    }

    [Fact]
    public void Objects_sharing_a_role_share_the_area()
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        VisualObject Body(string id) => new TextObject { Id = id, Frame = new(0, 0, 10, 10), Semantics = new Semantics { Role = "body" } };
        Run(session, new AddObjects(slide, [Body("a"), Body("b")]),
            new PutRule(new Rule { Id = "r", Apply = [new RulePlacement { Role = "body", X = 0, Y = 0.2, Width = 1, Height = 0.6 }] }));

        Run(session, [.. RuleEvaluator.Plan(session.Story).Commands]);

        Assert.Equal(new Rect(0, 108, 960, 162), session.Story.FindObject("a")!.Value.Object.Frame);
        Assert.Equal(new Rect(0, 270, 960, 162), session.Story.FindObject("b")!.Value.Object.Frame);
    }

    [Fact]
    public void Applying_rules_in_the_editor_is_one_undo_step_and_the_result_is_stored()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        editor.InsertText();
        var id = editor.Selection.Single();
        Assert.True(editor.SetSemantics(id, new Semantics { Role = "title" }));
        var before = editor.Session.Story;
        editor.SaveRule(new Rule { Id = "r", Apply = [new RulePlacement { Role = "title", X = 0, Y = 0, Style = "title" }] });

        editor.ApplyRules();

        Assert.Equal("Apply rules", editor.Session.UndoLabel);
        Assert.Contains("Changed 1", editor.Message);
        var read = StoryYaml.Read(StoryYaml.Write(editor.Session.Story)).Story.FindObject(id)!.Value.Object;
        Assert.Equal((0d, 0d, "title"), (read.Frame.X, read.Frame.Y, read.Style));
        editor.Undo();
        Assert.Equal(before.FindObject(id)!.Value.Object, editor.Session.Story.FindObject(id)!.Value.Object);
    }

    [Fact]
    public void A_rule_with_a_missing_style_is_refused()
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()));

        Assert.False(editor.SaveRule(new Rule { Id = "r", Apply = [new RulePlacement { Role = "title", Style = "nothing" }] }));
        Assert.True(editor.MessageIsError);
    }
}

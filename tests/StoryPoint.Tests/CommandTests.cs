using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Geometry;
using StoryPoint.Model;

namespace StoryPoint.Tests;

public class CommandTests
{
    private static DocumentSession Sample() => DocumentSession.Open(TestData.SampleFolder);

    private static ShapeObject Box(string id, double x, double y, double w = 100, double h = 50) => new() { Id = id, Frame = new(x, y, w, h) };

    private static (DocumentSession Session, string Slide) WithBoxes(params VisualObject[] objects)
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        Assert.True(session.Execute(CommandBatch.Of("add", new AddObjects(slide, [.. objects]))).Success);
        return (session, slide);
    }

    private static VisualObject Object(DocumentSession session, string id) => session.Story.FindObject(id)!.Value.Object;

    private static void Run(DocumentSession session, params ICommand[] commands)
    {
        var outcome = session.Execute(CommandBatch.Of("test", commands));
        Assert.True(outcome.Success, outcome.Error);
    }

    [Fact]
    public void A_failing_step_leaves_the_document_unchanged()
    {
        var session = Sample();
        var before = session.Story;

        var outcome = session.Execute(CommandBatch.Of("composite",
            new SetDocumentTitle("Changed"),
            new DeleteObjects(["obj-title"]),
            new MoveObjects(["obj-missing"], 1, 1)));

        Assert.False(outcome.Success);
        Assert.Same(before, session.Story);
        Assert.Equal(0, session.Version);
        Assert.Null(session.UndoLabel);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void A_batch_that_breaks_an_invariant_is_refused()
    {
        var session = Sample();

        var outcome = session.Execute(CommandBatch.Of("bad", new AddObjects("sl-tall", [Box("obj-title", 0, 0)])));

        Assert.False(outcome.Success);
        Assert.Contains("more than one", outcome.Error);
    }

    [Fact]
    public void A_composite_is_one_undo_step_and_redo_restores_it()
    {
        var session = Sample();
        var original = session.Story;
        Run(session, new SetDocumentTitle("New"), new MoveObjects(["obj-title"], 5, 5), new DeleteSlides(["sl-tall"]));
        var changed = session.Story;
        Assert.True(session.IsDirty);

        Assert.True(session.Undo());
        Assert.Same(original, session.Story);
        Assert.False(session.IsDirty);
        Assert.False(session.Undo());

        Assert.True(session.Redo());
        Assert.Same(changed, session.Story);
        Assert.Equal(3, session.Version);
    }

    [Fact]
    public void Random_edits_can_all_be_undone_and_redone()
    {
        var (session, slide) = WithBoxes(Box("a", 10, 10), Box("b", 200, 80), Box("c", 400, 300), Box("d", 600, 200));
        var random = new Random(7);
        var history = new List<string> { StoryYaml.Write(session.Story) };
        for (var i = 0; i < 150; i++)
        {
            var ids = session.Story.FindSlide(slide)!.Objects.Select(o => o.Id).ToImmutableArray();
            var some = ids.OrderBy(_ => random.Next()).Take(random.Next(1, ids.Length + 1)).ToImmutableArray();
            ICommand command = random.Next(8) switch
            {
                0 => new MoveObjects(some, random.Next(-50, 50), random.Next(-50, 50)),
                1 => new Reorder(some, (ZMove)random.Next(4)),
                2 => new AlignObjects(some, (AlignMode)random.Next(6)),
                3 => new SetAppearance(some) { Opacity = random.NextDouble() },
                4 when some.Length > 1 => new GroupObjects(some, Ids.New("g")),
                5 when session.Story.FindSlide(slide)!.Objects.OfType<GroupObject>().FirstOrDefault() is { } g => new Ungroup(g.Id),
                6 when ids.Length > 3 => new DeleteObjects([some[0]]),
                _ => new AddObjects(slide, [Box(Ids.New("o"), random.Next(900), random.Next(500))]),
            };
            var before = session.Version;
            var outcome = session.Execute(CommandBatch.Of("random", command));
            Assert.True(outcome.Success, outcome.Error);
            if (session.Version > before) history.Add(StoryYaml.Write(session.Story));
        }

        for (var i = history.Count - 2; i >= 0; i--)
        {
            Assert.True(session.Undo());
            Assert.Equal(history[i], StoryYaml.Write(session.Story));
        }
        foreach (var expected in history.Skip(1))
        {
            Assert.True(session.Redo());
            Assert.Equal(expected, StoryYaml.Write(session.Story));
        }
    }

    [Fact]
    public void A_stale_batch_is_refused_only_when_it_touches_something_that_changed()
    {
        var (session, _) = WithBoxes(Box("a", 0, 0), Box("b", 200, 0));
        var seen = session.Version;
        Run(session, new MoveObjects(["a"], 10, 0));

        var stale = session.Execute(new CommandBatch("late", [new MoveObjects(["a"], 1, 0)], ChangeOrigin.Assistant, seen));
        var unrelated = session.Execute(new CommandBatch("late", [new MoveObjects(["b"], 1, 0)], ChangeOrigin.Assistant, seen));

        Assert.False(stale.Success);
        Assert.True(unrelated.Success, unrelated.Error);
    }

    [Fact]
    public void Deleting_an_object_removes_references_to_it()
    {
        var session = Sample();

        Run(session, new DeleteObjects(["obj-code", "obj-explain", "obj-output"]));

        var slide = session.Story.FindSlide("sl-code")!;
        Assert.Empty(slide.Timeline);
        Assert.Null(slide.FindObject("obj-code"));
        // The group keeps the remaining card and still exists.
        Assert.Single(((GroupObject)slide.FindObject("obj-badge")!).Children);
    }

    [Fact]
    public void Deleting_the_last_children_removes_the_group()
    {
        var session = Sample();

        Run(session, new DeleteObjects(["obj-card", "obj-output"]));

        Assert.Null(session.Story.FindObject("obj-badge"));
        Assert.Null(((CodeObject)Object(session, "obj-code")).Run!.Output);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(250)]
    public void Group_and_ungroup_keep_objects_where_they_are(double groupRotation)
    {
        var (session, _) = WithBoxes(Box("a", 10, 20) with { Rotation = 15 }, Box("b", 300, 120));
        var before = new[] { "a", "b" }.Select(id => Object(session, id)).ToArray();
        Run(session, new GroupObjects(["a", "b"], "g"));
        var group = (GroupObject)Object(session, "g");
        Run(session, new SetFrames([new FrameChange("g", group.Frame, groupRotation)]));
        var expected = ((GroupObject)Object(session, "g")).Children.Select(c => Groups.ToParent((GroupObject)Object(session, "g"), c)).ToArray();

        Run(session, new Ungroup("g"));

        foreach (var (id, index) in new[] { ("a", 0), ("b", 1) })
        {
            var after = Object(session, id);
            Assert.Equal(expected[index].Frame, after.Frame);
            if (groupRotation == 0)
            {
                Assert.Equal(before[index].Frame.X, after.Frame.X, 6);
                Assert.Equal(before[index].Frame.Y, after.Frame.Y, 6);
                Assert.Equal(before[index].Rotation, after.Rotation, 6);
            }
        }
    }

    [Fact]
    public void Resizing_a_group_resizes_its_children()
    {
        var (session, _) = WithBoxes(Box("a", 0, 0), Box("b", 100, 50));
        Run(session, new GroupObjects(["a", "b"], "g"));

        Run(session, new SetFrames([new FrameChange("g", new Rect(0, 0, 400, 300), 0)]));

        Assert.Equal(new Rect(200, 150, 200, 150), Object(session, "b").Frame);
    }

    [Fact]
    public void Scaling_a_slide_scales_and_centres_without_touching_shared_styles()
    {
        var session = Sample();
        var styles = session.Story.Styles;

        Run(session, new ResizeSlide("sl-code", new Size(480, 480), ResizeMode.Scale));

        var slide = session.Story.FindSlide("sl-code")!;
        Assert.Equal(new Rect(24, 118.5, 432, 40.5), slide.FindObject("obj-title")!.Frame);
        Assert.Equal(20, ((TextObject)slide.FindObject("obj-title")!).Props.Size);
        Assert.Same(styles, session.Story.Styles);
        // The animated x of the explanation follows the same transformation.
        Assert.Equal(24, slide.Timeline[0].Steps[0].Animations[1].Keys[1].Value);
    }

    [Fact]
    public void Keeping_content_changes_only_the_surface()
    {
        var session = Sample();
        var objects = session.Story.FindSlide("sl-code")!.Objects;

        Run(session, new ResizeSlide("sl-code", new Size(360, 960), ResizeMode.Keep));

        Assert.Equal(objects, session.Story.FindSlide("sl-code")!.Objects);
    }

    [Fact]
    public void Formatting_a_range_splits_and_merges_runs()
    {
        var text = RichText.Plain("Hello world\nsecond");

        var bold = RichTextEdit.Format(text, new TextRange(0, 6, 1, 3), new TextProps { Bold = true });

        Assert.Equal(["Hello ", "world"], bold.Paragraphs[0].Runs.Select(r => r.Text));
        Assert.Equal(["sec", "ond"], bold.Paragraphs[1].Runs.Select(r => r.Text));
        Assert.Equal(text.PlainText, bold.PlainText);
        var again = RichTextEdit.Format(bold, new TextRange(0, 0, 0, 6), new TextProps { Bold = true });
        Assert.Single(again.Paragraphs[0].Runs);
    }

    [Fact]
    public void Formatting_never_splits_a_surrogate_pair()
    {
        var formatted = RichTextEdit.Format(RichText.Plain("a😀b"), new TextRange(0, 2, 0, 3), new TextProps { Italic = true });

        Assert.All(formatted.Paragraphs[0].Runs, r => Assert.True(StoryValidator.IsStorable(r.Text)));
        Assert.Equal("a😀b", formatted.PlainText);
    }

    [Fact]
    public void Reordering_changes_only_the_stacking_order()
    {
        var (session, slide) = WithBoxes(Box("a", 0, 0), Box("b", 0, 0), Box("c", 0, 0));
        string Order() => string.Concat(session.Story.FindSlide(slide)!.Objects.Select(o => o.Id));

        Run(session, new Reorder(["a"], ZMove.Forward));
        Assert.Equal("bac", Order());
        Run(session, new Reorder(["b"], ZMove.Front));
        Assert.Equal("acb", Order());
        Run(session, new Reorder(["b", "c"], ZMove.Back));
        Assert.Equal("cba", Order());
    }

    [Fact]
    public void Shifting_a_slide_crosses_section_borders()
    {
        var session = Sample();

        Run(session, new ShiftSlide("sl-tall", -1));

        Assert.Equal(2, session.Story.Sections[0].Slides.Length);
        Assert.Empty(session.Story.Sections[1].Slides);
    }

    [Fact]
    public void A_duplicated_slide_has_new_ids_and_consistent_references()
    {
        var session = Sample();
        var copy = Cloner.Slide(session.Story.FindSlide("sl-code")!);

        Run(session, new AddSlide(copy) { AfterSlideId = "sl-code" });

        Assert.Equal(copy.Id, session.Story.Sections[0].Slides[1].Id);
        var explanation = copy.Objects.OfType<TextObject>().Single(t => t.Semantics?.Role == "explanation");
        Assert.Contains(copy.Objects, o => o.Id == explanation.Semantics!.Relations[0].Target);
        Assert.Equal(explanation.Id, copy.Timeline[0].Steps[0].Animations[0].Target);
    }

    [Fact]
    public void Pasting_into_another_document_brings_resources_and_flattens_missing_styles()
    {
        var source = Sample();
        var content = ClipboardContent.Copy(source, "sl-code", ["obj-title", "obj-card", "obj-code"])!;
        var target = DocumentSession.New();
        var slide = target.Story.Slides.First().Id;

        var (batch, ids) = content.Paste(target, slide, 10);
        var outcome = target.Execute(batch);

        Assert.True(outcome.Success, outcome.Error);
        Assert.Equal(3, ids.Length);
        var title = (TextObject)Object(target, ids[0]);
        Assert.Null(title.Style);
        Assert.Equal(40, title.Props.Size);
        // The card was inside a group, so it is pasted with slide coordinates.
        Assert.Equal(new Rect(480, 423, 432, 63), ids.Select(i => Object(target, i)).OfType<ShapeObject>().Single().Frame);
        var code = ids.Select(i => Object(target, i)).OfType<CodeObject>().Single();
        Assert.NotNull(target.Content(code.Resource!));
        Assert.Null(code.Run);
    }

    [Fact]
    public void Imported_files_are_saved_only_while_referenced()
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        var resource = session.Import([1, 2, 3], @"C:\somewhere\My Photo!.PNG", ResourceKind.Image, "image/png");
        Run(session, new AddResource(resource), new AddObjects(slide, [new ImageObject { Id = "img", Frame = new(0, 0, 10, 10), Resource = resource.Id }]));
        var folder = Path.Combine(TestData.NewTemporaryFolder(), "doc");

        session.Save(folder, PackageKind.Folder);
        Assert.True(File.Exists(Path.Combine(folder, resource.Path)));
        Assert.EndsWith("-MyPhoto.png", resource.Path);
        Assert.False(session.IsDirty);

        session.Undo();
        Assert.True(session.IsDirty);
        var zip = Path.Combine(TestData.NewTemporaryFolder(), "doc" + PackageStore.ZipExtension);
        session.Save(zip, PackageKind.Zip);
        Assert.DoesNotContain(resource.Path, PackageStore.Load(zip).Package.Files.Keys);

        session.Redo();
        session.Save(zip, PackageKind.Zip);
        Assert.Empty(DocumentSession.Open(zip).Warnings);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("")]
    [InlineData(".hidden")]
    public void The_workspace_refuses_names_that_leave_it(string name) =>
        Assert.Throws<ArgumentException>(() => new Workspace(TestData.NewTemporaryFolder()).PathOf(name, PackageKind.Folder));

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(135)]
    public void Resizing_keeps_the_opposite_corner_in_place(double rotation)
    {
        var frame = new Rect(100, 100, 200, 80);
        var anchor = Shapes.Corners(frame, rotation)[0];

        var resized = Shapes.Resize(frame, rotation, Handle.SouthEast, new Vec(40, 25), keepAspect: false);

        var after = Shapes.Corners(resized, rotation)[0];
        Assert.Equal(anchor.X, after.X, 6);
        Assert.Equal(anchor.Y, after.Y, 6);
        Assert.NotEqual(frame.Width, resized.Width);
    }

    [Fact]
    public void Keeping_the_aspect_scales_both_sides_together()
    {
        var resized = Shapes.Resize(new Rect(0, 0, 200, 100), 0, Handle.East, new Vec(100, 0), keepAspect: true);

        Assert.Equal(300, resized.Width, 6);
        Assert.Equal(150, resized.Height, 6);
    }

    [Fact]
    public void Distribution_makes_equal_gaps()
    {
        Rect[] boxes = [new(0, 0, 10, 10), new(15, 0, 20, 10), new(90, 0, 10, 10)];

        var moves = Shapes.Distribute(boxes, DistributeAxis.Horizontal);

        Assert.Equal(40, boxes[1].X + moves[1].X);
    }

    [Fact]
    public void Snapping_finds_the_slide_centre()
    {
        var snapper = new Snapper(new Size(960, 540), []);

        var (correction, guides) = snapper.Snap(new Rect(433, 100, 100, 50), 6);

        Assert.Equal(-3, correction.X);
        Assert.Equal(new Guide(true, 480), Assert.Single(guides));
    }
}

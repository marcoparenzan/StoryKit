using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.UI;

namespace StoryPoint.Tests;

public class EditorTests
{
    private static EditorController Editor() => new(new Workspace(TestData.NewTemporaryFolder()));

    private static PointerInfo At(double x, double y, string? id = null, string? handle = null, bool shift = false, bool ctrl = false, bool alt = true, string? deep = null) =>
        new(x, y, id, deep ?? id, handle, shift, ctrl, alt, 1);

    private static VisualObject Add(EditorController editor, string id, Rect frame)
    {
        Assert.True(editor.Execute("add", new AddObjects(editor.Slide.Id, [new ShapeObject { Id = id, Frame = frame }])));
        return editor.Slide.FindObject(id)!;
    }

    [Fact]
    public void A_drag_is_previewed_and_becomes_one_change()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 100, 50));
        var version = editor.Session.Version;

        editor.PointerDown(At(150, 120, "a"));
        editor.PointerMove(At(160, 130, "a"));
        editor.PointerMove(At(180, 150, "a"));

        Assert.Equal(version, editor.Session.Version);
        Assert.Equal(new Rect(130, 130, 100, 50), editor.Slide.FindObject("a")!.Frame);

        editor.PointerUp(At(200, 170, "a"));

        Assert.Equal(version + 1, editor.Session.Version);
        Assert.Equal(new Rect(150, 150, 100, 50), editor.Slide.FindObject("a")!.Frame);
        editor.Undo();
        Assert.Equal(new Rect(100, 100, 100, 50), editor.Slide.FindObject("a")!.Frame);
    }

    [Fact]
    public void A_click_without_movement_changes_nothing()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 100, 50));
        var version = editor.Session.Version;

        editor.PointerDown(At(150, 120, "a"));
        editor.PointerUp(At(151, 120, "a"));

        Assert.Equal(version, editor.Session.Version);
        Assert.Equal(["a"], editor.Selection);
    }

    [Fact]
    public void Shift_click_adds_and_removes_and_dragging_moves_all()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(0, 0, 10, 10));
        Add(editor, "b", new Rect(50, 50, 10, 10));
        editor.Select("a");

        editor.PointerDown(At(55, 55, "b", shift: true));
        editor.PointerUp(At(55, 55, "b", shift: true));
        Assert.Equal(["a", "b"], editor.Selection);

        editor.PointerDown(At(5, 5, "a"));
        editor.PointerUp(At(25, 5, "a"));
        Assert.Equal(20, editor.Slide.FindObject("a")!.Frame.X);
        Assert.Equal(70, editor.Slide.FindObject("b")!.Frame.X);

        editor.PointerDown(At(30, 5, "a", shift: true));
        Assert.Equal(["b"], editor.Selection);
    }

    [Fact]
    public void Dragging_the_background_selects_what_it_touches()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 10, 10));
        Add(editor, "b", new Rect(500, 400, 10, 10));
        editor.Select();

        editor.PointerDown(At(50, 50));
        editor.PointerMove(At(150, 150));
        Assert.NotNull(editor.Marquee);
        editor.PointerUp(At(150, 150));

        Assert.Equal(["a"], editor.Selection);
        Assert.Null(editor.Marquee);
    }

    [Fact]
    public void Snapping_aligns_with_the_other_object_unless_alt_is_held()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 50, 50));
        Add(editor, "b", new Rect(300, 300, 50, 50));

        editor.PointerDown(At(320, 320, "b", alt: false));
        editor.PointerMove(At(123, 320, "b", alt: false));
        Assert.NotEmpty(editor.Guides);
        editor.PointerUp(At(123, 320, "b", alt: false));

        Assert.Equal(100, editor.Slide.FindObject("b")!.Frame.X);
        Assert.Empty(editor.Guides);
    }

    [Fact]
    public void A_child_of_a_rotated_group_follows_the_pointer()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 40, 40));
        Add(editor, "b", new Rect(200, 100, 40, 40));
        editor.Select("a", "b");
        editor.GroupSelection();
        var group = editor.Selection.Single();
        editor.SetFrameValue("rotation", 90);
        var before = EditorController.Place(editor.Slide, "a")!.Frame;

        editor.PointerDown(At(before.CenterX, before.CenterY, group, ctrl: true, deep: "a"));
        editor.PointerUp(At(before.CenterX + 30, before.CenterY + 10, group, ctrl: true, deep: "a"));

        var after = EditorController.Place(editor.Slide, "a")!.Frame;
        Assert.Equal(before.CenterX + 30, after.CenterX, 6);
        Assert.Equal(before.CenterY + 10, after.CenterY, 6);
    }

    [Fact]
    public void Rotation_by_handle_snaps_to_steps_with_shift()
    {
        var editor = Editor();
        Add(editor, "a", new Rect(100, 100, 100, 100));
        editor.Select("a");

        editor.PointerDown(At(150, 80, handle: "rotate"));
        editor.PointerUp(At(220, 152, handle: "rotate", shift: true));

        Assert.Equal(90, editor.Slide.FindObject("a")!.Rotation);
    }

    [Fact]
    public void Edited_text_keeps_the_formatting_of_its_origin()
    {
        var original = new RichText
        {
            Paragraphs =
            [
                new Paragraph { Align = TextAlign.Center, Runs = [new Run { Text = "Bold", Props = new TextProps { Bold = true } }, new Run { Text = " plain" }] },
            ],
        };

        var result = EditorController.Rebuild(original,
        [
            new EditedParagraph(0, [new EditedRun("Bolder", "0:0"), new EditedRun(" plain", "0:1")]),
            // A paragraph made by pressing Enter has no known origin of its own.
            new EditedParagraph(null, [new EditedRun("next\r\u0001", null)]),
        ]);

        Assert.Equal("Bolder plain\nnext\n", result.PlainText);
        Assert.True(result.Paragraphs[0].Runs[0].Props.Bold);
        Assert.Null(result.Paragraphs[0].Runs[1].Props.Bold);
        Assert.Equal(TextAlign.Center, result.Paragraphs[1].Align);
    }

    [Fact]
    public void Committing_unchanged_text_adds_no_undo_step()
    {
        var editor = Editor();
        editor.InsertText();
        editor.BeginTextEdit(editor.Selection.Single());
        var version = editor.Session.Version;

        editor.CommitText([new EditedParagraph(0, [new EditedRun("Text", "0:0")])]);

        Assert.Equal(version, editor.Session.Version);
    }

    [Fact]
    public void An_invalid_image_is_refused_and_a_png_is_sized_from_its_header()
    {
        var editor = Editor();
        editor.InsertImage([1, 2, 3], "x.png");
        Assert.True(editor.MessageIsError);

        var png = File.ReadAllBytes(Path.Combine(TestData.SampleFolder, "resources", "images", "pixel.png"));
        editor.InsertImage(png, "pixel.png");

        Assert.False(editor.MessageIsError);
        Assert.IsType<ImageObject>(editor.Selected.Single().Local);
        Assert.Equal(new ImageInfo("image/png", 1, 1), ImageInfo.Read(png));
    }

    [Fact]
    public void Deleting_the_current_slide_selects_a_neighbour_and_the_last_one_can_go()
    {
        var editor = Editor();
        var first = editor.Slide.Id;
        editor.AddSlide();
        editor.DeleteSlide();
        Assert.Equal(first, editor.Slide.Id);

        editor.DeleteSlide();
        Assert.False(editor.HasSlide);
        editor.AddSlide();
        Assert.True(editor.HasSlide);
    }

    [Fact]
    public void A_failed_save_reports_the_problem_and_keeps_the_document_dirty()
    {
        var editor = Editor();
        editor.InsertText();

        Assert.False(editor.Save("../outside", Format.PackageKind.Folder));

        Assert.True(editor.MessageIsError);
        Assert.True(editor.Session.IsDirty);
        Assert.Null(editor.DocumentName);
    }
}

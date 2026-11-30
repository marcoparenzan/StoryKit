using System.Collections.Immutable;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Export.Pdf;
using StoryPoint.Format;
using StoryKit.Highlighting.TextMate;
using StoryPoint.Interop.Pptx;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;
using StoryPoint.UI;
using UglyToad.PdfPig;

namespace StoryPoint.Tests;

/// <summary>Slides of one document composed by hand on the sheets of another one, and hidden objects.</summary>
public class CopiedSlideTests(RenderingFixture fixture) : IClassFixture<RenderingFixture>
{
    private static EditorController Editor(string? folder = null) => new(new Workspace(folder ?? TestData.NewTemporaryFolder()));

    private static void Run(DocumentSession session, params ICommand[] commands)
    {
        var outcome = session.Execute(CommandBatch.Of("test", commands));
        Assert.True(outcome.Success, outcome.Error);
    }

    private static List<SlideObject> Copies(EditorController editor) => [.. editor.Slide.Objects.OfType<SlideObject>()];

    /// <summary>
    /// Two slides that depend on their document in every way a copy has to leave behind: shared styles, palette colors,
    /// a picture used twice, a hidden object, an animation and notes.
    /// </summary>
    private static DocumentSession Source(string path)
    {
        var session = DocumentSession.New();
        var first = session.Story.Slides.First();
        var picture = session.Import(FakeImages.Png, "photo.png", ResourceKind.Image, "image/png");
        Run(session, new AddResource(picture),
            new SetSlideProperties(first.Id, "Opening", new SlideBackground { Color = "palette:muted", Image = picture.Id }, null),
            new AddObjects(first.Id,
            [
                new TextObject { Id = "words", Frame = new Rect(40, 40, 600, 100), Style = "title", Body = RichText.Plain("Alpha words") },
                new ShapeObject { Id = "box", Frame = new Rect(40, 200, 200, 100), Style = "card", Paint = new Paint { StrokeWidth = 5 } },
                new ImageObject { Id = "photo", Frame = new Rect(400, 200, 100, 100), Resource = picture.Id },
                new TextObject { Id = "secret", Frame = new Rect(40, 400, 300, 60), Body = RichText.Plain("Hidden words"), Hidden = true },
            ]),
            new SetTimeline(first.Id,
            [
                new AnimationSequence
                {
                    Id = "move", Steps =
                    [
                        new AnimationStep
                        {
                            Animations =
                            [
                                new Animate { Target = "box", Property = AnimatedProperty.X, DurationMs = 100, Keys = [new(0, 0), new(1, 250)] },
                            ],
                        },
                    ],
                },
            ]),
            new SetSlideTexts(first.Id, RichText.Plain("What it is about"), RichText.Plain("Only for the speaker")),
            new AddSlide(new Slide
            {
                Id = "tall", Title = "Closing", Size = new Size(540, 960),
                Objects = [new ImageObject { Id = "again", Frame = new Rect(0, 0, 540, 540), Resource = picture.Id }],
            }));
        session.Save(path, PackageKind.Zip, overwrite: true);
        return session;
    }

    /// <summary>A pages document with both slides of a source kept in the documents folder.</summary>
    private static (EditorController Editor, DocumentSession Source, string Path) Composed(bool bordered = true)
    {
        var editor = Editor();
        Directory.CreateDirectory(editor.Workspace.Root);
        var path = editor.Workspace.PathOf("source", PackageKind.Zip);
        var source = Source(path);
        editor.NewPages(PageFormat.A4, PageSizes.Of(PageFormat.A4));
        var read = editor.ReadSource(path)!;
        Assert.True(editor.ImportSlides(read, [.. read.Story.Slides.Select(s => s.Id)], bordered), editor.Message);
        return (editor, source, path);
    }

    [Fact]
    public void A_copy_owes_nothing_to_the_styles_of_its_document_and_brings_its_files_once()
    {
        var (editor, source, _) = Composed();

        var copy = Copies(editor)[0];

        Assert.Equal(new SlideSource("source.storypoint", source.Story.Slides.First().Id), copy.Source);
        Assert.Equal(["words", "box", "photo"], copy.Content.Objects.Select(o => o.Id));
        Assert.All(copy.Content.Objects, o => Assert.Null(o.Style));
        var words = (TextObject)copy.Content.Objects[0];
        Assert.Equal((44d, true, "#1B1F24"), (words.Props.Size!.Value, words.Props.Bold!.Value, words.Props.Color));
        var card = (ShapeObject)copy.Content.Objects[1];
        Assert.Equal(("#EEF2F5", "#0B6E99", 5d), (card.Paint.Fill, card.Paint.Stroke, card.Paint.StrokeWidth!.Value));
        // The state a static output shows, without the animation that leads there.
        Assert.Equal(250, card.Frame.X);
        Assert.Empty(copy.Content.Timeline);
        Assert.Null(copy.Content.Notes);
        Assert.Equal("What it is about", copy.Content.Description!.PlainText);
        Assert.Equal("#EEF2F5", copy.Content.Background!.Color);
        var resource = Assert.Single(editor.Session.Story.Resources);
        Assert.All(Copies(editor).SelectMany(c => c.Content.UsedResources()), id => Assert.Equal(resource.Id, id));
        Assert.Equal(3, Copies(editor).SelectMany(c => c.Content.UsedResources()).Count());
    }

    [Fact]
    public void Copies_are_laid_out_on_an_empty_sheet_and_removed_in_one_step()
    {
        var (editor, _, _) = Composed();
        var sheet = editor.Slide.Size;
        var copies = Copies(editor);

        Assert.Equal(2, copies.Count);
        Assert.Equal(copies.Select(c => c.Id), editor.Selection);
        Assert.All(copies, c =>
        {
            Assert.True(c.Frame.X >= 0 && c.Frame.Y >= 0 && c.Frame.Right <= sheet.Width && c.Frame.Bottom <= sheet.Height, c.Frame.ToString());
            Assert.Equal(c.Content.Size.Height / c.Content.Size.Width, c.Frame.Height / c.Frame.Width, 4);
            Assert.Equal("#1B1F24", c.Paint.Stroke);
        });
        Assert.False(Shapes(copies[0], copies[1]));

        editor.Undo();

        Assert.Empty(editor.Slide.Objects);
        Assert.Empty(editor.Session.Story.Resources);

        static bool Shapes(SlideObject a, SlideObject b) => Geometry.Shapes.Intersects(a.Frame, b.Frame);
    }

    [Fact]
    public void The_pages_document_is_stored_and_read_back_with_its_copies_and_hidden_objects()
    {
        var (editor, _, _) = Composed(bordered: false);
        editor.Select(Copies(editor)[1].Id);
        editor.HideSelection();
        var file = Path.Combine(TestData.NewTemporaryFolder(), "board.storypoint");

        Assert.True(editor.SaveTo(file, PackageKind.Zip), editor.Message);
        var back = DocumentSession.Open(file);

        Assert.Equal(StoryYaml.Write(editor.Session.Story), StoryYaml.Write(back.Story));
        var copies = back.Story.Slides.Single().Objects.Cast<SlideObject>().ToList();
        Assert.Equal([false, true], copies.Select(c => c.Hidden));
        Assert.Equal(Paint.None, copies[0].Paint);
        Assert.NotNull(back.Content(back.Story.Resources.Single().Id));
    }

    [Fact]
    public void A_copy_that_would_need_styles_or_missing_files_is_refused()
    {
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First().Id;
        SlideObject Copy(VisualObject inside) => new()
        {
            Id = "copy", Frame = new Rect(0, 0, 96, 54),
            Content = new Slide { Id = "inner", Objects = [inside] },
        };

        foreach (var wrong in new VisualObject[]
        {
            new ShapeObject { Id = "a", Frame = new Rect(0, 0, 10, 10), Paint = new Paint { Fill = "palette:accent" } },
            new ShapeObject { Id = "a", Frame = new Rect(0, 0, 10, 10), Style = "card" },
            new ImageObject { Id = "a", Frame = new Rect(0, 0, 10, 10), Resource = "res-none" },
        })
        {
            var outcome = session.Execute(CommandBatch.Of("test", new AddObjects(slide, [Copy(wrong)])));
            Assert.False(outcome.Success);
            Assert.Contains("in the copied slide", outcome.Error);
        }
        // The ids inside a copy are its own: they may repeat those of the document.
        Run(session, new AddObjects(slide, [Copy(new ShapeObject { Id = slide, Frame = new Rect(0, 0, 10, 10) })]));
    }

    [Fact]
    public void A_copy_is_taken_again_keeping_its_place_width_and_border()
    {
        var (editor, source, path) = Composed();
        var before = Copies(editor)[0];
        editor.UpdateCopies([.. Copies(editor).Select(c => c.Id)], anyPlace: false);
        Assert.Equal("2 slides already up to date.", editor.Message);
        var version = editor.Session.Version;

        var first = source.Story.Slides.First().Id;
        Run(source, new SetText("words", RichText.Plain("Beta words")), new ResizeSlide(first, new Size(960, 960), ResizeMode.Keep));
        source.Save(path, PackageKind.Zip, overwrite: true);
        editor.UpdateCopies([.. Copies(editor).Select(c => c.Id)], anyPlace: false);

        Assert.Equal("Updated 1 slide. 1 slide already up to date.", editor.Message);
        Assert.False(editor.MessageIsError);
        Assert.Equal(version + 1, editor.Session.Version);
        var after = Copies(editor)[0];
        Assert.Equal("Beta words", ((TextObject)after.Content.Objects[0]).Body.PlainText);
        Assert.Equal((before.Frame.X, before.Frame.Width, before.Frame.Width), (after.Frame.X, after.Frame.Width, after.Frame.Height));
        Assert.Equal(before.Frame.CenterY, after.Frame.CenterY, 2);
        Assert.Equal(before.Paint, after.Paint);
        Assert.Single(editor.Session.Story.Resources);
    }

    [Fact]
    public void What_cannot_be_taken_again_stays_and_can_get_another_original()
    {
        var (editor, source, path) = Composed();
        Run(source, new DeleteSlides(["tall"]));
        var moved = editor.Workspace.PathOf("renamed", PackageKind.Zip);
        source.Save(path, PackageKind.Zip, overwrite: true);
        var ids = Copies(editor).Select(c => c.Id).ToArray();

        editor.UpdateCopies(ids, anyPlace: false);

        Assert.True(editor.MessageIsError);
        Assert.Contains("'Closing' is no longer in source.storypoint.", editor.Message);
        Assert.Equal(2, Copies(editor).Count);

        File.Move(path, moved);
        editor.UpdateCopies(ids, anyPlace: false);
        Assert.Contains("was not found", editor.Message);

        var other = editor.ReadSource(moved)!;
        Assert.True(editor.ReplaceCopy(ids[1], other, other.Story.Slides.First().Id), editor.Message);
        Assert.Equal(("renamed.storypoint", "Opening"), (Copies(editor)[1].Source!.Document, Copies(editor)[1].Content.Title));
    }

    [Fact]
    public void Documents_outside_the_documents_folder_are_read_only_where_any_place_is_allowed()
    {
        var editor = Editor();
        var path = Path.Combine(TestData.NewTemporaryFolder(), "elsewhere.storypoint");
        Source(path);
        editor.NewPages(PageFormat.A3, PageSizes.Of(PageFormat.A3));
        var read = editor.ReadSource(path)!;
        Assert.True(editor.ImportSlides(read, ["tall"], bordered: true), editor.Message);
        var copy = Copies(editor)[0];
        Assert.Equal(path, copy.Source!.Document);

        editor.UpdateCopies([copy.Id], anyPlace: false);
        Assert.Contains("outside the documents folder", editor.Message);
        editor.UpdateCopies([copy.Id], anyPlace: true);
        Assert.Equal("1 slide already up to date.", editor.Message);

        Assert.True(editor.Execute("test", new ReplaceCopiedSlide(copy.Id, copy.Content, new SlideSource(@"\\server\share\a.storypoint", "tall"))));
        editor.UpdateCopies([copy.Id], anyPlace: true);
        Assert.Contains("on the network", editor.Message);
        Assert.True(editor.Execute("test", new ReplaceCopiedSlide(copy.Id, copy.Content, new SlideSource("../a.storypoint", "tall"))));
        editor.UpdateCopies([copy.Id], anyPlace: true);
        Assert.Contains("is not the name of a document", editor.Message);
    }

    [Fact]
    public void A_copy_is_drawn_like_its_slide_and_picked_as_one_object()
    {
        var (editor, _, _) = Composed();
        var copy = Copies(editor)[0];

        var render = fixture.Renderer.Render(editor.Session.Story, editor.Slide, editor.Session.Content);
        var svg = new SvgWriter(id => "image:" + id, "t").Document(render);

        Assert.Contains($"data-id=\"{copy.Id}\"", svg);
        Assert.Equal(2, svg.Split("data-id=").Length - 1);
        Assert.Contains("Alpha", svg);
        Assert.DoesNotContain("Hidden words", svg);
        Assert.Contains("scale(", svg);

        editor.Select(copy.Id);
        editor.HideSelection();
        var without = new SvgWriter(id => "image:" + id, "t").Document(
            fixture.Renderer.Render(editor.Session.Story, editor.Slide, editor.Session.Content));
        Assert.DoesNotContain("Alpha", without);
    }

    [Fact]
    public void Hidden_objects_stay_in_the_document_until_shown_again()
    {
        var (editor, _, _) = Composed();
        var ids = Copies(editor).Select(c => c.Id).ToArray();
        editor.Select(ids[0]);

        editor.HideSelection();

        Assert.Empty(editor.Selection);
        Assert.Equal([ids[0]], editor.HiddenObjects.Select(o => o.Id));
        editor.SelectAll();
        Assert.Equal([ids[1]], editor.Selection);
        editor.Select(ids[0]);
        Assert.Empty(editor.Selection);

        editor.Unhide(ids[0]);

        Assert.Empty(editor.HiddenObjects);
        Assert.Equal([ids[0]], editor.Selection);
    }

    [Fact]
    public void Resizing_a_copy_keeps_its_proportions_and_laying_out_places_the_copies_again()
    {
        var (editor, _, _) = Composed();
        var tall = Copies(editor)[1];
        editor.Select(tall.Id);

        editor.SetFrameValue("width", 90);

        Assert.Equal((90d, 160d), (Copies(editor)[1].Frame.Width, Copies(editor)[1].Frame.Height));
        editor.Select();
        Assert.True(editor.LayOut(ArrangeMode.Grid, 1, 20, 10), editor.Message);
        var copies = Copies(editor);
        Assert.True(copies[0].Frame.Bottom <= copies[1].Frame.Y);
        Assert.All(copies, c => Assert.True(c.Frame.X >= 20 - 0.01 && c.Frame.Right <= editor.Slide.Size.Width - 20 + 0.01));
        Assert.False(editor.LayOut(ArrangeMode.Grid, 1, 500, 10));
        Assert.Contains("no room", editor.Message);
    }

    [Theory]
    [InlineData(ArrangeMode.Grid)]
    [InlineData(ArrangeMode.Flow)]
    public void Arranged_items_fit_the_surface_in_order_with_their_proportions(ArrangeMode mode)
    {
        var surface = new Size(600, 840);
        Size[] items = [new(960, 540), new(960, 540), new(540, 960), new(720, 720), new(960, 540)];

        var frames = SlideArrangement.Arrange(surface, items, mode, 0, 20, 10);

        Assert.Equal(items.Length, frames.Length);
        for (var i = 0; i < frames.Length; i++)
        {
            var f = frames[i];
            Assert.True(f.X >= 19.99 && f.Y >= 19.99 && f.Right <= 580.01 && f.Bottom <= 820.01, f.ToString());
            // Frames are stored to a thousandth of a unit.
            Assert.Equal(items[i].Height / items[i].Width, f.Height / f.Width, 2);
            for (var j = 0; j < i; j++) Assert.False(Geometry.Shapes.Intersects(f, frames[j]), $"{j} and {i} overlap");
        }
        if (mode == ArrangeMode.Flow) Assert.All(frames, f => Assert.Equal(frames[0].Width, f.Width, 3));
        Assert.Empty(SlideArrangement.Arrange(surface, items, mode, 0, 400, 10));
    }

    [Fact]
    public void Slides_added_one_at_a_time_fill_the_page_and_are_marked_as_used()
    {
        var editor = Editor();
        Directory.CreateDirectory(editor.Workspace.Root);
        var path = editor.Workspace.PathOf("source", PackageKind.Zip);
        var source = Source(path);
        editor.NewPages(PageFormat.A4, PageSizes.Of(PageFormat.A4));
        editor.ShowImport(anyPlace: false);
        Assert.True(editor.ShowsImport);
        Assert.True(editor.ChooseSource(path), editor.Message);
        var first = source.Story.Slides.First().Id;

        Assert.True(editor.AddFromSource(first), editor.Message);
        Assert.True(editor.AddFromSource("tall"), editor.Message);
        Assert.True(editor.AddFromSource(first), editor.Message);

        var copies = Copies(editor);
        var sheet = editor.Slide.Size;
        Assert.Equal([copies[2].Id], editor.Selection);
        // The longer sides match; two beside each other from the top left, the third below the first.
        Assert.Equal(copies[0].Frame.Width, copies[1].Frame.Height, 2);
        Assert.Equal(copies[0].Frame.Width, copies[2].Frame.Width, 2);
        Assert.Equal(copies[0].Frame.Y, copies[1].Frame.Y);
        Assert.True(copies[1].Frame.X > copies[0].Frame.Right);
        Assert.Equal(copies[0].Frame.X, copies[2].Frame.X);
        Assert.True(copies[2].Frame.Y > copies[0].Frame.Bottom);
        Assert.All(copies, c => Assert.True(c.Frame.Right <= sheet.Width && c.Frame.Bottom <= sheet.Height, c.Frame.ToString()));
        Assert.False(Geometry.Shapes.Intersects(copies[2].Frame, copies[1].Frame));
        Assert.Single(editor.Session.Story.Resources);
        Assert.Equal([1], editor.PagesWith("tall"));

        editor.AddSlide();
        Assert.True(editor.AddFromSource("tall", new Geometry.Vec(10, 800)), editor.Message);
        var dropped = Copies(editor).Single();
        // Under the pointer, but kept on the page.
        Assert.Equal(0, dropped.Frame.X);
        Assert.Equal(sheet.Height, dropped.Frame.Bottom, 2);
        Assert.Equal([1, 2], editor.PagesWith("tall"));
        Assert.Equal([1], editor.PagesWith(first));

        editor.Undo();
        Assert.Empty(editor.Slide.Objects);
    }

    [Fact]
    public void A_full_page_says_so_and_the_slides_not_used_yet_can_be_added_together()
    {
        var editor = Editor();
        var path = Path.Combine(TestData.NewTemporaryFolder(), "source.storypoint");
        Source(path);
        editor.NewPages(PageFormat.A5, PageSizes.Of(PageFormat.A5));
        editor.ShowImport(anyPlace: true);
        Assert.True(editor.ChooseSource(path), editor.Message);
        for (var i = 0; i < 12; i++) Assert.True(editor.AddFromSource("tall"), editor.Message);
        Assert.Contains("no free room", editor.Message);

        editor.AddSlide();
        Assert.True(editor.AddRemaining(), editor.Message);

        Assert.Equal("Opening", Copies(editor).Single().Content.Title);
        Assert.False(editor.AddRemaining());
    }

    [Fact]
    public void The_panel_reads_a_document_again_after_it_is_saved()
    {
        var editor = Editor();
        var path = Path.Combine(TestData.NewTemporaryFolder(), "source.storypoint");
        var source = Source(path);
        editor.NewPages(PageFormat.A4, PageSizes.Of(PageFormat.A4));
        Assert.True(editor.ChooseSource(path), editor.Message);

        Run(source, new SetText("words", RichText.Plain("Saved later")));
        source.Save(path, PackageKind.Zip, overwrite: true);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Assert.True(editor.AddFromSource(source.Story.Slides.First().Id), editor.Message);

        Assert.Equal("Saved later", ((TextObject)Copies(editor).Single().Content.Objects[0]).Body.PlainText);
    }

    [Fact]
    public void Documents_used_before_are_offered_again_and_the_panel_opens_on_the_one_of_the_copies()
    {
        var folder = TestData.NewTemporaryFolder();
        var list = Path.Combine(folder, "recent.txt");
        EditorController Window() => new(new Workspace(Path.Combine(folder, "documents")), recent: new RecentDocuments(list));
        var story = Path.Combine(folder, "story.storypoint");
        var other = Path.Combine(folder, "other.storypoint");
        var source = Source(story);
        Source(other);

        var first = Window();
        Assert.True(first.OpenPath(other), first.Message);
        // The open document is not offered to itself.
        Assert.Empty(first.KnownDocuments(anyPlace: true));
        first.NewPages(PageFormat.A4, PageSizes.Of(PageFormat.A4));
        first.ShowImport(anyPlace: true);
        Assert.Equal(other, first.SourceDocument!.Location);
        Assert.True(first.ChooseSource(story), first.Message);
        Assert.True(first.AddFromSource(source.Story.Slides.First().Id), first.Message);
        var pages = Path.Combine(folder, "pages.storypoint");
        Assert.True(first.SaveTo(pages, PackageKind.Zip), first.Message);
        Assert.True(first.ChooseSource(other), first.Message);

        // Another day: the list is read from its file.
        var second = Window();
        Assert.True(second.OpenPath(pages), second.Message);
        second.ShowImport(anyPlace: true);

        Assert.Equal(story, second.SourceDocument!.Location);
        Assert.Equal([other, story], second.KnownDocuments(anyPlace: true));
        // A browser is offered only what is in the documents folder.
        Assert.Empty(second.KnownDocuments(anyPlace: false));
    }

    [Fact]
    public void A_free_place_is_found_from_the_top_and_left()
    {
        var surface = new Size(100, 100);

        Assert.Equal(new Rect(5, 5, 40, 20), SlideArrangement.FreeSpot(surface, [], new Size(40, 20), 5, 2));
        Assert.Equal(new Rect(47, 5, 40, 20), SlideArrangement.FreeSpot(surface, [new Rect(5, 5, 40, 20)], new Size(40, 20), 5, 2));
        Assert.Equal(new Rect(5, 27, 90, 20), SlideArrangement.FreeSpot(surface, [new Rect(5, 5, 40, 20)], new Size(90, 20), 5, 2));
        Assert.Null(SlideArrangement.FreeSpot(surface, [new Rect(5, 5, 90, 90)], new Size(10, 10), 5, 2));
    }

    [Fact]
    public void The_pdf_has_one_sheet_per_slide_at_real_size_without_hidden_objects()
    {
        var (editor, _, _) = Composed();
        editor.AddSlide();
        editor.InsertText();
        editor.HideSelection();
        using var exporter = new PdfExporter(new PageRenderer(fixture.Renderer), fixture.Fonts);

        var result = exporter.Export(editor.Session.Story, editor.Session.Content);

        using var pdf = PdfDocument.Open(result.Bytes);
        Assert.Equal(2, pdf.NumberOfPages);
        Assert.Equal(595.276, pdf.GetPage(1).Width, 0.5);
        Assert.Equal(841.89, pdf.GetPage(1).Height, 0.5);
        var words = string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value));
        Assert.Contains("Alpha", words);
        Assert.DoesNotContain("Hidden", words);
        Assert.Empty(pdf.GetPage(2).Letters);
        Assert.Empty(result.Warnings);
        var placed = PageLayoutEngine.Layout(editor.Session.Story).Pages[0].Slides[0];
        Assert.Equal(1, placed.Scale, 6);
    }

    [Fact]
    public void PowerPoint_gets_each_copy_as_a_valid_group_and_no_hidden_object()
    {
        var (editor, _, _) = Composed();
        editor.Select(Copies(editor)[1].Id);
        editor.HideSelection();

        var export = new PptxConverter(new TextMateHighlighter()).Export(editor.Session.Story, editor.Session.Content,
            new PresentationExportOptions(editor.Slide.Size, "#202020"));

        using var document = PresentationDocument.Open(new MemoryStream(export.Bytes), false);
        Assert.Empty(new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(document, TestContext.Current.CancellationToken)
            .Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var xml = document.PresentationPart!.SlideParts.Single().Slide!.OuterXml;
        Assert.Equal(1, xml.Split("<p:grpSp>").Length - 1);
        Assert.Contains("Alpha words", xml);
        Assert.DoesNotContain("Closing", xml);
        Assert.DoesNotContain("Hidden words", xml);
        Assert.Contains(export.Notes, n => n.Message.StartsWith("Copied slides became groups"));
        Assert.Contains(export.Notes, n => n.Message == "Hidden objects are not exported.");
    }

    [Fact]
    public void A_copy_pasted_into_another_document_takes_its_files_with_it()
    {
        var (editor, _, _) = Composed();
        var content = ClipboardContent.Copy(editor.Session, editor.Slide.Id, [Copies(editor)[0].Id])!;
        var other = DocumentSession.New();

        var (batch, ids) = content.Paste(other, other.Story.Slides.First().Id, 0);

        Assert.True(other.Execute(batch).Success);
        var pasted = (SlideObject)other.Story.Slides.First().FindObject(ids[0])!;
        var resource = Assert.Single(other.Story.Resources);
        Assert.All(pasted.Content.UsedResources(), id => Assert.Equal(resource.Id, id));
    }

    [Fact]
    public void Copies_cross_the_process_boundary_of_scripts_and_are_found_by_their_words()
    {
        var (editor, _, _) = Composed();
        var copy = Copies(editor)[0];
        var json = CommandJson.Write([new AddObjects(editor.Slide.Id, [copy with { Id = "twin" }]), new SetHidden(["twin"], true)]);

        Assert.True(editor.Execute(new CommandBatch("test", [.. CommandJson.Read(json)])), editor.Message);

        var found = new Rules.ObjectQuery { Type = "slide", Text = "alpha" }.Run(editor.Session.Story).Select(m => m.Object.Id);
        Assert.Equal([copy.Id, "twin"], found);
    }
}

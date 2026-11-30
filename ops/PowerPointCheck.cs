#:project ../src/StoryPoint.Interop.Pptx/StoryPoint.Interop.Pptx.csproj
#:project ../src/StoryKit.Highlighting.TextMate/StoryKit.Highlighting.TextMate.csproj
#:property PublishAot=false
// Optional check that needs PowerPoint installed (Windows). It opens, hidden, a file exported by StoryPoint, renders
// its slides to pictures, makes a presentation with PowerPoint's own layouts, imports it and exports it again.
// Usage, from the repository root: dotnet run --file ops/PowerPointCheck.cs -- <outputFolder>
// It does nothing while PowerPoint is open. Look at the pictures: only opening is checked automatically.
using System.Diagnostics;
using System.Runtime.InteropServices;
using StoryKit.Packages;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryKit.Highlighting.TextMate;
using StoryPoint.Interop.Pptx;
using StoryPoint.Model;

if (!OperatingSystem.IsWindows()) return 2;
var work = Path.GetFullPath(args[0]);
var sample = Path.GetFullPath(Path.Combine("docs", "format", "sample"));
Directory.CreateDirectory(work);

// Never touch a PowerPoint the person is using: quitting it would close their work.
if (Process.GetProcessesByName("POWERPNT").Length > 0)
{
    Console.WriteLine("PowerPoint is running: nothing done.");
    return 2;
}

var converter = new PptxConverter(new TextMateHighlighter());
var session = DocumentSession.Open(sample);
var picture = session.Story.Resources.First(r => r.Kind == ResourceKind.Image);
var outcome = session.Execute(new CommandBatch("more",
[
    new AddSlide(new Slide
    {
        Id = "sl-all", Title = "Everything", Size = new Size(720, 720), Background = new SlideBackground { Color = "#112233" },
        Notes = RichText.Plain("Notes of the third slide"),
        Objects =
        [
            new TextObject { Id = "t", Frame = new Rect(30, 30, 400, 160), Rotation = -8, Paint = new Paint { Fill = "#FFFFFFCC", Stroke = "#000000", CornerRadius = 10 },
                Body = new RichText { Paragraphs =
                [
                    new Paragraph { List = ListKind.Number, Runs = [new Run { Text = "numbered", Props = new TextProps { Bold = true } }] },
                    new Paragraph { List = ListKind.Bullet, Level = 1, Runs = [new Run { Text = "bullet & <symbols>" }] },
                ] } },
            new ShapeObject { Id = "s1", Frame = new Rect(460, 40, 110, 90), Geometry = "triangle", Paint = new Paint { Fill = "#E8710A" } },
            new ShapeObject { Id = "s2", Frame = new Rect(590, 40, 100, 90), Geometry = "diamond", Paint = new Paint { Stroke = "#33DD77", StrokeWidth = 4, Dash = DashStyle.Dashed } },
            new LineObject { Id = "l", Frame = new Rect(60, 230, 300, 80), FlipY = true, StartCap = "dot", EndCap = "arrow", Paint = new Paint { Stroke = "#FFFFFF", StrokeWidth = 3 } },
            new ImageObject { Id = "i", Frame = new Rect(480, 180, 160, 160), Resource = picture.Id, Opacity = 0.6 },
            new GroupObject { Id = "g", Frame = new Rect(40, 360, 220, 120), Rotation = 10, Children =
                [new ShapeObject { Id = "c", Frame = new Rect(0, 0, 220, 120), Geometry = "ellipse", Paint = new Paint { Fill = "#0B6E99" } }] },
            new CodeObject { Id = "k", Frame = new Rect(290, 380, 400, 220), Language = "csharp", LineNumbers = true, Highlight = "2",
                Source = "int[] prices = [10, 20, 12];\nvar total = prices.Sum();\nConsole.WriteLine(total);" },
        ],
    }),
]));
if (!outcome.Success) throw new InvalidOperationException(outcome.Error);

var exported = Path.Combine(work, "exported.pptx");
File.WriteAllBytes(exported, converter.Export(session.Story, session.Content, new PresentationExportOptions(SlidePresets.Landscape, "#404040")).Bytes);

var type = Type.GetTypeFromProgID("PowerPoint.Application") ?? throw new InvalidOperationException("PowerPoint is not registered.");
dynamic app = Activator.CreateInstance(type)!;
try
{
    // msoTrue = -1, msoFalse = 0: read only, not untitled, no window.
    dynamic opened = app.Presentations.Open(exported, -1, 0, 0);
    Console.WriteLine($"PowerPoint {app.Version} opened the exported file: {opened.Slides.Count} slides, "
        + $"sections {opened.SectionProperties.Count}, size {opened.PageSetup.SlideWidth} x {opened.PageSetup.SlideHeight}");
    for (var i = 1; i <= opened.Slides.Count; i++)
    {
        dynamic slide = opened.Slides[i];
        Console.WriteLine($"  slide {i}: {slide.Shapes.Count} shapes, notes page {slide.HasNotesPage}");
        slide.Export(Path.Combine(work, $"slide{i}.png"), "PNG", 960, 540);
    }
    opened.Close();

    // A presentation made by PowerPoint itself, with its theme, layouts and placeholders.
    dynamic made = app.Presentations.Add(0);
    dynamic first = made.Slides.Add(1, 1);          // title slide
    first.Shapes[1].TextFrame.TextRange.Text = "Made in PowerPoint";
    first.Shapes[2].TextFrame.TextRange.Text = "With its own layouts";
    first.NotesPage.Shapes.Placeholders[2].TextFrame.TextRange.Text = "A note written in PowerPoint";
    dynamic second = made.Slides.Add(2, 2);         // title and content
    second.Shapes[1].TextFrame.TextRange.Text = "Content";
    second.Shapes[2].TextFrame.TextRange.Text = "First point\rSecond point\rThird, indented";
    second.Shapes[2].TextFrame.TextRange.Paragraphs(3).IndentLevel = 2;
    dynamic third = made.Slides.Add(3, 12);         // blank
    third.Shapes.AddShape(5, 60, 60, 200, 120).TextFrame.TextRange.Text = "Rounded";
    third.Shapes.AddShape(92, 320, 60, 150, 150);  // star
    third.Shapes.AddShape(9, 520, 60, 180, 120).TextFrame.TextRange.Text = "Oval";
    dynamic table = third.Shapes.AddTable(2, 3, 60, 260, 600, 100).Table;
    for (var r = 1; r <= 2; r++)
        for (var c = 1; c <= 3; c++)
            table.Cell(r, c).Shape.TextFrame.TextRange.Text = $"r{r} c{c}";
    third.Shapes.AddConnector(1, 60, 420, 360, 480).Line.EndArrowheadStyle = 2;
    third.Shapes.AddPicture(Path.Combine(work, "slide1.png"), 0, -1, 520, 380, 240, 135);
    made.SectionProperties.AddBeforeSlide(1, "Opening");
    made.SectionProperties.AddBeforeSlide(3, "Shapes");
    var original = Path.Combine(work, "made.pptx");
    made.SaveAs(original);
    for (var i = 1; i <= 3; i++) made.Slides[i].Export(Path.Combine(work, $"made{i}.png"), "PNG", 960, 540);
    made.Close();

    var imported = converter.Import(File.ReadAllBytes(original), "made.pptx");
    var story = imported.Package.Story;
    Console.WriteLine($"Imported: {story.Slides.Count()} slides of {story.Metadata.DefaultSlideSize}, sections {string.Join(", ", story.Sections.Select(s => s.Name + "(" + s.Slides.Length + ")"))}");
    foreach (var slide in story.Slides)
    {
        Console.WriteLine($"  {slide.Title}: notes '{slide.Notes?.PlainText}'");
        foreach (var o in slide.Objects.Flatten())
            Console.WriteLine($"    {o.GetType().Name} {o.Semantics?.Role} [{o.Frame.X:0},{o.Frame.Y:0} {o.Frame.Width:0}x{o.Frame.Height:0}] "
                + (o is TextObject t ? $"'{t.Body.PlainText.ReplaceLineEndings(" / ")}' size {t.Body.Paragraphs[0].Runs[0].Props.Size} {t.Body.Paragraphs[0].Runs[0].Props.Color} list {t.Body.Paragraphs[0].List} {t.Paint.Fill}" : o is ShapeObject s ? $"{s.Geometry} {s.Paint.Fill}" : ""));
    }
    foreach (var note in imported.Notes) Console.WriteLine($"  report {note.Kind}: {note.Message} [{string.Join(",", note.Slides)}]");

    // The imported document goes out again, and PowerPoint opens that too.
    var again = Path.Combine(work, "again.pptx");
    var copy = DocumentSession.Recover(imported.Package, null, PackageKind.Folder, null);
    File.WriteAllBytes(again, converter.Export(copy.Story, copy.Content, new PresentationExportOptions(story.Metadata.DefaultSlideSize, "#000000")).Bytes);
    dynamic reopened = app.Presentations.Open(again, -1, 0, 0);
    Console.WriteLine($"PowerPoint opened the re-exported file: {reopened.Slides.Count} slides");
    for (var i = 1; i <= reopened.Slides.Count; i++) reopened.Slides[i].Export(Path.Combine(work, $"again{i}.png"), "PNG", 960, 540);
    reopened.Close();
    copy.Save(Path.Combine(work, "imported.storypoint"), PackageKind.Zip);
}
finally
{
    if (app.Presentations.Count == 0) app.Quit();
    Marshal.FinalReleaseComObject(app);
    GC.Collect();
    GC.WaitForPendingFinalizers();
}
// PowerPoint can outlive the references to its objects. None was running before, so one that is still here and has
// no window is the one started above.
foreach (var left in Process.GetProcessesByName("POWERPNT"))
    if (!left.WaitForExit(15_000) && left.MainWindowHandle == 0)
    {
        left.Kill();
        Console.WriteLine("The hidden PowerPoint did not leave by itself and was ended.");
    }
return 0;

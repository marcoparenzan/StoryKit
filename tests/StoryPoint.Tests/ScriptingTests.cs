using System.Collections.Immutable;
using CodeSharp;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Geometry;
using StoryPoint.Model;
using StoryPoint.Scripting;
using StoryPoint.Scripting.CSharp;

namespace StoryPoint.Tests;

/// <summary>Checks of the C# adapter against the CodeSharp contract.</summary>
public class CSharpLanguageTests
{
    private static ILanguageSession Session(TextWriter? output = null, Dictionary<string, object?>? variables = null) =>
        new CSharpLanguage().CreateSession(new SessionOptions { Output = output, Variables = variables });

    [Fact]
    public async Task State_survives_between_runs_and_sessions_share_nothing()
    {
        await using var first = Session();
        await using var second = Session();

        Assert.True((await first.RunAsync("var x = 20;", TestContext.Current.CancellationToken)).Success);
        var result = await first.EvaluateAsync("x + 1", TestContext.Current.CancellationToken);

        Assert.Equal(21, result.Value);
        Assert.Equal(20, first.Variables["x"]);
        Assert.False((await second.EvaluateAsync("x", TestContext.Current.CancellationToken)).Success);
    }

    [Fact]
    public async Task Variables_of_the_host_are_typed_in_the_script()
    {
        await using var session = Session(variables: new() { ["text"] = "hello" });
        session.SetVariable("number", 4);

        var result = await session.EvaluateAsync("text.Length + number", TestContext.Current.CancellationToken);

        Assert.True(result.Success, string.Join(" ", result.Diagnostics));
        Assert.Equal(9, result.Value);
        session.SetVariable("number", 10);
        Assert.Equal(15, (await session.EvaluateAsync("text.Length + number", TestContext.Current.CancellationToken)).Value);
    }

    [Fact]
    public async Task Errors_are_results_with_positions()
    {
        await using var session = Session();

        var syntax = await session.RunAsync(new SourceText("var a = 1;\nvar b = ;", "s.csx"), TestContext.Current.CancellationToken);
        var runtime = await session.RunAsync("throw new InvalidOperationException(\"boom\");", TestContext.Current.CancellationToken);
        var check = await session.CheckAsync("int c = \"text\";", TestContext.Current.CancellationToken);

        Assert.Equal(2, syntax.Diagnostics[0].Span!.Start.Line);
        Assert.Contains("boom", runtime.Diagnostics[0].Message);
        Assert.NotEmpty(check);
        Assert.Empty(await session.CheckAsync("int d = 1;", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_cancelled_token_throws()
    {
        await using var session = Session();
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await session.RunAsync("1", source.Token));
    }
}

public class CommandJsonTests
{
    [Fact]
    public void Every_command_survives_the_process_boundary()
    {
        var story = DocumentSession.Open(TestData.SampleFolder).Story;
        var text = new TextObject
        {
            Id = "new-text", Frame = new Rect(1, 2, 3, 4), Body = RichText.Plain("a\nb"), Props = new TextProps { Bold = true },
            Semantics = new Semantics { Role = "body", Tags = ["x"], Relations = [new Relation("explains", "obj-code")] },
        };
        var group = new GroupObject { Id = "new-group", Frame = new(0, 0, 10, 10), Children = [new CodeObject { Id = "new-code", Frame = new(0, 0, 5, 5), Language = "csharp", Source = "1" }] };
        var animation = new AnimationSequence
        {
            Id = "seq-new", Trigger = SequenceTrigger.Advance,
            Steps = [new AnimationStep { Animations = [new Animate { Target = "obj-title", Property = AnimatedProperty.Opacity, DurationMs = 10, Keys = [new(0, 0), new(1, 1)] }] }],
        };
        ImmutableArray<ICommand> commands =
        [
            new AddObjects("sl-code", [text, group]), new SetFrames([new FrameChange("new-text", new(5, 5, 50, 50), 10)]), new MoveObjects(["new-text"], 1, 1),
            new SetAppearance(["new-text"]) { Opacity = 0.5, Paint = new Paint { Fill = "#000000" } }, new Reorder(["new-text"], ZMove.Back),
            new AlignObjects(["new-text"], AlignMode.Left), new SetText("new-text", RichText.Plain("changed")),
            new FormatText(["new-text"], new TextProps { Italic = true }) { Range = new TextRange(0, 0, 0, 2) },
            new FormatParagraphs(["new-text"]) { Align = TextAlign.Center, LineSpacing = 1.2 }, new SetCode("new-code", "python", "2") { Theme = "dark" },
            new SetShapeGeometry(["obj-card"], "ellipse"), new SetLineCaps(["obj-arrow"], "dot", "arrow"), new SetSemantics("new-text", null),
            new UseStyle(["new-text"], "ts-body"), new SetContinuity("new-text", "c"), new SetRunAction("new-code", new RunAction { Output = "new-text" }),
            new PutScript(new Script { Id = "s2", Language = "csharp", Source = "x" }), new DeleteScript("s2"),
            new GroupObjects(["obj-explain", "new-text"], "g2"), new Ungroup("g2"),
            new DistributeObjects(["obj-title", "obj-explain", "new-text"], DistributeAxis.Vertical),
            new DeleteObjects(["new-group"]), new AddSlide(new Slide { Id = "new-slide" }) { AfterSlideId = "sl-code" },
            new ShiftSlide("new-slide", 1), new SetSlideProperties("new-slide", "t", new SlideBackground { Color = "#111111" }, new SlideBorder()),
            new ResizeSlide("new-slide", new Size(100, 100), ResizeMode.Keep), new SetSlideTexts("new-slide", RichText.Plain("d"), null),
            new SetSlidePlayback("new-slide", new Transition { Kind = "continuity", DurationMs = 5 }, "initial"),
            new SetTimeline("sl-code", [animation]), new PutPlacement(new Placement { Slide = "new-slide", Width = 9 }),
            new ChangePlacements(["new-slide"]) { SetWidth = true, Width = 20, BreakBefore = BreakKind.Row }, new SetSlideBorder(["new-slide"], null),
            new AddSection("sec-new", "n"), new SetSection("sec-new") { Collapsed = true }, new MoveSlides(["new-slide"], "sec-new"),
            new ShiftSection("sec-new", -1), new DeleteSection("sec-new", true), new DeleteSlides(["new-slide"]),
            new SetDocumentTitle("T"), new SetDefaultSlideSize(new Size(2, 3)), new PutColor(new NamedColor("c1", "#222222")),
            new PutTextStyle(new TextStyle("t1", new TextProps { Size = 3 })), new PutShapeStyle(new ShapeStyle("p1", new Paint())),
            new PutSlideBorderStyle(new ShapeStyle("b1", new Paint { StrokeWidth = 2 })), new PutRule(new Rule { Id = "r9", Apply = [new RulePlacement { Role = "title", X = 0 }] }),
            new DeleteRule("r9"), new SetPageLayout(new PageLayout { Rows = 4 }), new SetPresentation(new Presentation { Background = "#333333" }),
            new AddResource(new Resource { Id = "res-x", Kind = ResourceKind.Image, Path = "resources/images/x.png", MediaType = "image/png", Sha256 = new string('0', 64) }),
            new AddObjects("sl-code", [new SlideObject { Id = "new-copy", Frame = new(0, 0, 96, 54), Content = new Slide { Id = "inner" }, Source = new SlideSource("a", "b") }]),
            new ReplaceCopiedSlide("new-copy", new Slide { Id = "inner", Title = "again", Size = new Size(10, 10) }, null),
            new SetHidden(["new-copy"], true),
        ];
        Assert.Equal(CommandJson.Types.Select(t => t.Name), commands.Select(c => c.GetType().Name).Distinct().Order(StringComparer.Ordinal));

        var read = CommandJson.Read(CommandJson.Write(commands));

        var direct = new CommandBatch("a", commands).Apply(story);
        var crossed = new CommandBatch("b", [.. read]).Apply(story);
        Assert.Equal(StoryYaml.Write(direct), StoryYaml.Write(crossed));
    }

    [Theory]
    [InlineData("[{\"$command\":\"NoSuchCommand\"}]")]
    [InlineData("[null]")]
    [InlineData("{}")]
    [InlineData("[{\"Title\":\"x\"}]")]
    public void Unknown_content_is_refused(string json) =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => CommandJson.Read(json));
}

/// <summary>Scripts run in real worker processes.</summary>
public class ScriptRunnerTests
{
    private static string Worker => Path.Combine(AppContext.BaseDirectory, "StoryPoint.ScriptWorker.dll");

    private static ProcessScriptRunner Runner(double seconds = 60, long megabytes = 768) =>
        new(Worker, new ScriptLimits(TimeSpan.FromSeconds(seconds), megabytes * 1024 * 1024));

    private static async Task<(ScriptResult Result, DocumentSession Session)> Run(string language, string source, double seconds = 60, long megabytes = 768)
    {
        var session = DocumentSession.Open(TestData.SampleFolder);
        var request = new ScriptRequest(language, source, "test", session.Story) { CurrentSlideId = "sl-tall", SelectedIds = ["obj-title-2"] };
        var result = await Runner(seconds, megabytes).RunAsync(request, TestContext.Current.CancellationToken);
        return (result, session);
    }

    private static Story Apply(DocumentSession session, ScriptResult result)
    {
        var outcome = session.Execute(new CommandBatch("script", result.Commands, ChangeOrigin.Script));
        Assert.True(outcome.Success, outcome.Error);
        return session.Story;
    }

    [Theory]
    [InlineData("csharp", """
        var slide = story.CurrentSlide;
        for (var i = 0; i < 3; i++) slide.AddShape("ellipse", 20 + i * 100, 600, 80, 80);
        story.Selected[0].Text = "Changed";
        var box = slide.AddText("new", 10, 700, 200, 40, role: "caption");
        box.Format(size: 12, bold: true);
        box.X += 5;
        slide.Animate(box.Id, "opacity", 0, 1, 500);
        Console.WriteLine($"{story.Slides.Length} slides, {box.X}");
        """)]
    [InlineData("python", """
        slide = story.CurrentSlide
        for i in range(3):
            slide.AddShape("ellipse", 20 + i * 100, 600, 80, 80)
        story.Selected[0].Text = "Changed"
        box = slide.AddText("new", 10, 700, 200, 40, None, "caption")
        box.Format(12, None, True)
        box.X = box.X + 5
        slide.Animate(box.Id, "opacity", 0, 1, 500)
        print(f"{len(story.Slides)} slides, {int(box.X)}")
        """)]
    public async Task A_script_changes_the_document_through_commands(string language, string source)
    {
        var (result, session) = await Run(language, source);

        Assert.True(result.Success, string.Join("\n", result.Errors));
        Assert.Equal("2 slides, 15\n", result.Output);
        var before = session.Story;
        var after = Apply(session, result);
        var slide = after.FindSlide("sl-tall")!;
        Assert.Equal(6, slide.Objects.Length);
        Assert.Equal("Changed", ((TextObject)slide.FindObject("obj-title-2")!).Body.PlainText);
        var added = (TextObject)slide.Objects[^1];
        Assert.Equal((15d, "caption", 12d), (added.Frame.X, added.Semantics!.Role, added.Props.Size!.Value));
        Assert.Single(slide.Timeline);
        session.Undo();
        Assert.Same(before, session.Story);
    }

    [Theory]
    [InlineData("csharp", "story.Title = \"x\"; throw new Exception(\"stop here\");", "stop here")]
    [InlineData("csharp", "story.Object(\"nothing\").X = 1;", "nothing")]
    [InlineData("python", "story.Title = 'x'\nraise ValueError('stop here')", "stop here")]
    [InlineData("python", "def broken(:", "")]
    [InlineData("cobol", "DISPLAY 'x'.", "cannot be run")]
    public async Task A_failing_script_changes_nothing(string language, string source, string message)
    {
        var (result, _) = await Run(language, source);

        Assert.False(result.Success);
        Assert.Empty(result.Commands);
        Assert.Contains(message, string.Join(" ", result.Errors));
    }

    [Theory]
    [InlineData("csharp", "while (true) { }")]
    [InlineData("python", "while True:\n    pass")]
    public async Task An_endless_script_is_stopped(string language, string source)
    {
        var started = DateTime.UtcNow;

        var (result, _) = await Run(language, source, seconds: 6);

        Assert.False(result.Success);
        Assert.Contains("stopped after", result.Errors[0]);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_script_cannot_take_unlimited_memory()
    {
        var (result, _) = await Run("csharp",
            "var all = new System.Collections.Generic.List<byte[]>(); while (true) { var b = new byte[16_000_000]; Array.Fill(b, (byte)1); all.Add(b); }",
            megabytes: 400);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("memory", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_script_cannot_start_another_process()
    {
        var (result, _) = await Run("csharp", """
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true });
            Console.WriteLine("started " + p.Id);
            """);

        Assert.False(result.Success);
        Assert.DoesNotContain("started", result.Output);
    }

    [Fact]
    public async Task Settings_of_the_application_are_not_passed_to_the_script()
    {
        Environment.SetEnvironmentVariable("AzureAIFoundry__ApiKey", "secret-of-the-application");
        try
        {
            var (result, _) = await Run("csharp", "Console.Write(Environment.GetEnvironmentVariable(\"AzureAIFoundry__ApiKey\") ?? \"absent\");");

            Assert.Equal("absent", result.Output);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AzureAIFoundry__ApiKey", null);
        }
    }

    [Fact]
    public async Task Output_is_bounded_and_files_cannot_be_added()
    {
        var (long_, _) = await Run("csharp", "for (var i = 0; i < 100000; i++) Console.WriteLine(i);");
        Assert.True(long_.Success);
        Assert.True(long_.Output.Length <= ScriptHost.OutputLimit + 20);
        Assert.EndsWith("[output cut]", long_.Output);

        var (files, _) = await Run("csharp", """
            story.Execute(new AddResource(new Resource { Id = "res-x", Kind = ResourceKind.Image, Path = "resources/images/x.png", MediaType = "image/png", Sha256 = new string('0', 64) }));
            """);
        Assert.False(files.Success);
        Assert.Empty(files.Commands);
    }

    [Fact]
    public async Task Cancelling_ends_the_worker()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(3));
        var story = DocumentSession.New().Story;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().RunAsync(new ScriptRequest("csharp", "while (true) { }", "t", story), source.Token));
    }

    [Fact]
    public void A_missing_worker_is_reported() =>
        Assert.Contains("not installed", new ProcessScriptRunner(@"D:\nothing\worker.dll").Unavailable);
}

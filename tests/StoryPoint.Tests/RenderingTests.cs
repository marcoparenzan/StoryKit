using System.Collections.Immutable;
using System.Xml.Linq;
using StoryPoint.Application;
using StoryKit.Highlighting.TextMate;
using StoryPoint.Model;
using StoryPoint.Rendering;
using StoryPoint.Text;

namespace StoryPoint.Tests;

public sealed class RenderingFixture : IDisposable
{
    public FontLibrary Fonts { get; } = new(TestData.FontFolder);
    public SlideRenderer Renderer => field ??= new(Fonts, new TextMateHighlighter());
    public void Dispose() => Fonts.Dispose();
}

public class RenderingTests(RenderingFixture fixture) : IClassFixture<RenderingFixture>
{
    private static readonly GlyphStyle Plain = new(FontLibrary.Sans, 20, false, false, false, "#000000");

    private LaidText Layout(string text, double width, TextAlign align = TextAlign.Left, double height = 500) =>
        new TextLayoutEngine(fixture.Fonts).Layout([new StyledParagraph([new StyledRun(text, Plain)], Plain) { Align = align }], width, height);

    private static string TextOf(LaidLine line) => string.Join("", line.Fragments.Select(f => f.Text));

    [Fact]
    public void Words_wrap_inside_the_width_and_nothing_is_lost()
    {
        const string text = "The quick brown fox jumps over the lazy dog and keeps running until the page ends";

        var laid = Layout(text, 150);

        Assert.True(laid.Lines.Length > 3);
        Assert.All(laid.Lines.SelectMany(l => l.Fragments), f => Assert.True(f.X + f.Width <= 150.01, f.Text));
        Assert.Equal(text.Replace(" ", ""), string.Concat(laid.Lines.Select(TextOf)).Replace(" ", ""));
    }

    [Fact]
    public void A_long_word_is_split_and_a_tiny_box_still_ends()
    {
        var laid = Layout(new string('m', 60), 100);
        Assert.True(laid.Lines.Length > 1);
        Assert.Equal(60, laid.Lines.Sum(l => TextOf(l).Length));

        var tiny = Layout("abc 😀def", 1);
        Assert.Equal("abc😀def", string.Concat(tiny.Lines.Select(TextOf)).Replace(" ", ""));
    }

    [Fact]
    public void Explicit_breaks_and_empty_paragraphs_make_lines()
    {
        Assert.Equal(3, Layout("a\n\nb", 200).Lines.Length);
        Assert.Equal(2, Layout("a\n", 200).Lines.Length);
        Assert.Single(Layout("", 200).Lines);
    }

    [Fact]
    public void Alignment_positions_the_line()
    {
        var left = Layout("Hi", 200).Lines[0].Fragments[0];
        var center = Layout("Hi", 200, TextAlign.Center).Lines[0].Fragments[0];
        var right = Layout("Hi", 200, TextAlign.Right).Lines[0].Fragments[0];

        Assert.Equal(0, left.X);
        Assert.Equal((200 - left.Width) / 2, center.X, 6);
        Assert.Equal(200 - left.Width, right.X, 6);
    }

    [Fact]
    public void Justified_lines_reach_the_right_edge_except_the_last()
    {
        var laid = Layout("one two three four five six seven eight nine ten eleven twelve", 160, TextAlign.Justify);

        Assert.All(laid.Lines.Take(laid.Lines.Length - 1), l => Assert.Equal(160, l.Fragments[^1].X + l.Fragments[^1].Width, 0.5));
        var last = laid.Lines[^1].Fragments[^1];
        Assert.True(last.X + last.Width < 159);
    }

    [Fact]
    public void Overflow_is_reported() => Assert.True(Layout("a\nb\nc\nd", 100, height: 30).Overflows);

    [Fact]
    public void Missing_fonts_get_a_substitute()
    {
        Assert.Equal(FontLibrary.Mono, fixture.Fonts.Resolve("Consolas"));
        Assert.Equal(FontLibrary.Sans, fixture.Fonts.Resolve("A Font Nobody Has"));
        Assert.False(fixture.Fonts.IsAvailable("Consolas"));
    }

    private string Svg(DocumentSession session, Slide slide) =>
        new SvgWriter(id => "/res/" + id, "t").Document(fixture.Renderer.Render(session.Story, slide, session.Content));

    [Fact]
    public void Sample_slides_render_as_well_formed_svg_with_every_object()
    {
        var session = DocumentSession.Open(TestData.SampleFolder);
        foreach (var slide in session.Story.Slides)
        {
            var document = XDocument.Parse(Svg(session, slide));

            var ids = document.Descendants().Attributes("data-id").Select(a => a.Value).ToHashSet();
            Assert.Equal(slide.Objects.Flatten().Select(o => o.Id).Order(), ids.Order());
        }
        var code = Svg(session, session.Story.FindSlide("sl-code")!);
        Assert.Contains("WriteLine", code);
        Assert.DoesNotContain("Remember", code);
        Assert.DoesNotContain("A calm slide", code);
    }

    [Fact]
    public void Document_text_cannot_inject_markup()
    {
        const string attack = "\"'><script>alert(1)</script>&";
        var session = DocumentSession.New();
        var slide = session.Story.Slides.First();
        Assert.True(session.Execute(Commands.CommandBatch.Of("add", new Commands.AddObjects(slide.Id,
        [
            new TextObject { Id = "t", Frame = new(0, 0, 900, 200), Body = RichText.Plain(attack), Props = new TextProps { Font = attack } },
            new CodeObject { Id = "c", Frame = new(0, 200, 900, 200), Language = attack, Source = attack },
        ]))).Success);

        var svg = Svg(session, session.Story.FindSlide(slide.Id)!);

        Assert.DoesNotContain(XDocument.Parse(svg).Descendants(), e => e.Name.LocalName == "script");
        Assert.DoesNotContain("<script", svg);
    }

    [Theory]
    [InlineData("csharp", "public class A { string s = \"x\"; } // note")]
    [InlineData("python", "def f(x):\n    return \"y\"  # note")]
    public void Code_is_highlighted(string language, string source)
    {
        var spans = new TextMateHighlighter().Highlight(source.Split('\n'), language, dark: false);

        Assert.True(spans.SelectMany(s => s).Select(s => s.Color).Distinct().Count() >= 2);
    }

    [Fact]
    public void An_unknown_language_is_shown_without_colors() =>
        Assert.All(new TextMateHighlighter().Highlight(["x"], "no-such-language", false), Assert.Empty);

    [Fact]
    public void Highlight_ranges_are_parsed() => Assert.Equal([2, 5, 6, 7], SlideRenderer.Lines("2,5-7").Order());
}

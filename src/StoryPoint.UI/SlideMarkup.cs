using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using StoryPoint.Application;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;
using StoryPoint.Text;

namespace StoryPoint.UI;

/// <summary>The markup of a slide for the canvas, the thumbnails and the text editing surface.</summary>
public sealed class SlideMarkup(SlideRenderer renderer, PageRenderer pages, FontLibrary fonts, AssetStore assets)
{
    private readonly ConditionalWeakTable<GroupNode, string> fragments = new();

    public SlideRender Render(DocumentSession session, Story story, Slide slide) => renderer.Render(story, slide, session.Content);

    /// <summary>The address of a picture of the document, or null when it cannot be shown.</summary>
    public string? Url(DocumentSession session, string resourceId) =>
        session.Story.Resources.FirstOrDefault(r => r.Id == resourceId) is { } r && session.Content(resourceId) is { } bytes
            ? assets.Publish(r.Sha256, r.MediaType, bytes) : null;

    private SvgWriter Writer(DocumentSession session, string scope) => new(id => Url(session, id), scope);

    /// <summary>A whole slide for the presentation; it fills the space given to it without distortion.</summary>
    public string Screen(DocumentSession session, Slide slide) =>
        Writer(session, "show").Document(Render(session, session.Story, slide));

    /// <summary>The content of one page of the page view.</summary>
    public string Page(DocumentSession session, Story story, LayoutResult layout, LayoutPage page, int number)
    {
        var render = pages.Render(story, layout, page, session.Content);
        return Writer(session, "page" + number).Fragment([.. render.Background, .. render.Slides]);
    }

    public string Object(DocumentSession session, GroupNode node) =>
        fragments.GetValue(node, n => Writer(session, "c-" + n.Id).Fragment(n));

    public string Background(DocumentSession session, SlideRender slide) => Writer(session, "cb").Fragment(slide.Background);

    /// <param name="scope">Tells apart drawings of slides that may have the same id, such as those of two documents.</param>
    public string Thumbnail(DocumentSession session, Slide slide, string? scope = null) =>
        Writer(session, scope ?? "t-" + slide.Id).Document(Render(session, session.Story, slide));

    /// <summary>Editable HTML for text that is not on a slide, such as notes, at the size of the interface.</summary>
    public string RichEditor(Story story, RichText text) => TextEditor(story, new TextObject
    {
        Id = "rich", Frame = default, Props = new TextProps { Size = 14 },
        Body = text.Paragraphs.IsEmpty ? RichText.Empty : text,
    });

    /// <summary>
    /// Editable HTML for a text box. Elements carry the position they come from, so that the edited result can keep
    /// the formatting of the original.
    /// </summary>
    public string TextEditor(Story story, TextObject text)
    {
        var paragraphs = new StyleResolver(story.Styles).Paragraphs(text);
        var html = new StringBuilder();
        var number = 0;
        for (var p = 0; p < paragraphs.Length; p++)
        {
            var paragraph = paragraphs[p];
            var first = paragraph.Runs.Length > 0 ? paragraph.Runs[0].Style : paragraph.EndStyle;
            number = paragraph.List == ListKind.Number ? number + 1 : 0;
            var indent = (paragraph.Level + (paragraph.List == ListKind.None ? 0 : 1)) * 1.5 * first.Size;

            html.Append("<p data-p=\"").Append(p).Append('"');
            if (paragraph.List == ListKind.Bullet) html.Append(" data-marker=\"•\"");
            if (paragraph.List == ListKind.Number) html.Append(" data-marker=\"").Append(number).Append(".\"");
            html.Append(" style=\"text-align:").Append(paragraph.Align.ToString().ToLowerInvariant())
                .Append(";margin:").Append(N(p == 0 ? 0 : paragraph.SpaceBefore)).Append("px 0 ").Append(N(paragraph.SpaceAfter)).Append("px 0")
                .Append(";padding-left:").Append(N(indent)).Append("px;--indent:").Append(N(1.5 * first.Size)).Append("px;")
                .Append(Css(first, paragraph.LineSpacing)).Append("\">");
            for (var r = 0; r < paragraph.Runs.Length; r++)
            {
                var run = paragraph.Runs[r];
                html.Append("<span data-r=\"").Append(p).Append(':').Append(r).Append("\" style=\"").Append(Css(run.Style, paragraph.LineSpacing)).Append("\">")
                    .Append(WebUtility.HtmlEncode(run.Text).Replace("\n", "<br>"))
                    .Append("</span>");
            }
            var content = string.Concat(paragraph.Runs.Select(r => r.Text));
            // A browser needs a final break to show an empty line.
            if (content.Length == 0 || content.EndsWith('\n')) html.Append("<br>");
            html.Append("</p>");
        }
        return html.ToString();
    }

    private string Css(GlyphStyle style, double lineSpacing)
    {
        var face = fonts.Face(style.Family, style.Bold, style.Italic);
        // Colors are validated by the model; the family comes from the font library.
        return WebUtility.HtmlEncode(
            $"font-family:'{SvgWriter.FontFamily(face.Family)}';font-size:{N(style.Size)}px;font-weight:{(style.Bold ? "bold" : "normal")};" +
            $"font-style:{(style.Italic ? "italic" : "normal")};text-decoration:{(style.Underline ? "underline" : "none")};color:{style.Color};" +
            $"line-height:{N((face.Ascent + face.Descent + face.LineGap) * lineSpacing)}");
    }

    private static string N(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);
}

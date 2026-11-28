using System.Collections.Immutable;
using StoryPoint.Geometry;
using StoryPoint.Layout;
using StoryPoint.Model;

namespace StoryPoint.Rendering;

/// <summary>A page as a display list, in points.</summary>
public sealed record PageRender(Size Size, ImmutableArray<Node> Background, ImmutableArray<GroupNode> Slides);

/// <summary>
/// Draws a laid-out page from the same display lists as the editor, so the page view and the export cannot differ.
/// Descriptions, notes and editing decorations are never part of it.
/// </summary>
public sealed class PageRenderer(SlideRenderer slides)
{
    public PageRender Render(Story story, LayoutResult layout, LayoutPage page, Func<string, ImmutableArray<byte>?> content)
    {
        var styles = new StyleResolver(story.Styles);
        var area = new Rect(0, 0, layout.PageSize.Width, layout.PageSize.Height);
        var byId = story.Slides.ToDictionary(s => s.Id);
        return new PageRender(
            layout.PageSize,
            [new RectNode(area, styles.Color(story.Layout.Page.Background) ?? "#FFFFFF", null)],
            [.. page.Slides.Select(placed => Slide(story, styles, byId[placed.SlideId], placed, content))]);
    }

    private GroupNode Slide(Story story, StyleResolver styles, Slide slide, PlacedSlide placed, Func<string, ImmutableArray<byte>?> content)
    {
        // A static output shows the moment the slide asks for.
        var render = slides.Render(story, Animation.Timeline.Static(slide), content);
        var thickness = (placed.Outer.Width - placed.Content.Width) / 2;
        var radius = Math.Max(placed.Border.CornerRadius ?? 0, 0);
        var local = new Rect(thickness, thickness, placed.Content.Width, placed.Content.Height);

        // The slide is cut to its surface, then drawn at its scale.
        var surface = new GroupNode([new GroupNode([.. render.Background, .. render.Objects]) { Scale = placed.Scale }])
        {
            X = local.X, Y = local.Y,
            Clip = new Rect(0, 0, local.Width, local.Height),
            ClipRadius = Math.Max(radius - thickness, 0),
        };
        var children = ImmutableArray.CreateBuilder<Node>();
        children.Add(surface);
        if (thickness > 0 && styles.Color(placed.Border.Stroke) is { } color)
        {
            // The line is centred half its width inside the outer frame, so it never covers the slide.
            var line = new Rect(thickness / 2, thickness / 2, placed.Outer.Width - thickness, placed.Outer.Height - thickness);
            children.Add(new RectNode(line, null, new Stroke(color, thickness, placed.Border.Dash ?? DashStyle.Solid),
                Math.Max(radius - thickness / 2, 0)));
        }
        return new GroupNode(children.ToImmutable()) { Id = slide.Id, X = placed.Outer.X, Y = placed.Outer.Y };
    }
}

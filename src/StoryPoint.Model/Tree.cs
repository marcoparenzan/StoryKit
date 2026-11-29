using System.Collections.Immutable;

namespace StoryPoint.Model;

/// <summary>Lookups and non-destructive edits of the document tree.</summary>
public static class Tree
{
    /// <summary>The objects and, recursively, the children of groups.</summary>
    public static IEnumerable<VisualObject> Flatten(this IEnumerable<VisualObject> objects)
    {
        foreach (var item in objects)
        {
            yield return item;
            if (item is GroupObject group)
                foreach (var child in group.Children.Flatten()) yield return child;
        }
    }

    /// <summary>The ids of the resources a slide shows, also through the slides copied into it.</summary>
    public static IEnumerable<string> UsedResources(this Slide slide) =>
        slide.Background?.Image is { } image
            ? slide.Objects.UsedResources().Prepend(image)
            : slide.Objects.UsedResources();

    public static IEnumerable<string> UsedResources(this IEnumerable<VisualObject> objects) =>
        objects.Flatten().SelectMany(o => o switch
        {
            ImageObject i => [i.Resource],
            CodeObject { Resource: { } code } => [code],
            SlideObject s => s.Content.UsedResources(),
            _ => Enumerable.Empty<string>(),
        });

    public static Slide? FindSlide(this Story story, string id) => story.Slides.FirstOrDefault(s => s.Id == id);

    public static Section? SectionOf(this Story story, string slideId) =>
        story.Sections.FirstOrDefault(s => s.Slides.Any(x => x.Id == slideId));

    public static VisualObject? FindObject(this Slide slide, string id) => slide.Objects.Flatten().FirstOrDefault(o => o.Id == id);

    public static (Slide Slide, VisualObject Object)? FindObject(this Story story, string id)
    {
        foreach (var slide in story.Slides)
            if (slide.FindObject(id) is { } found) return (slide, found);
        return null;
    }

    public static TextStyle? TextStyle(this Styles styles, string? id) => styles.Text.FirstOrDefault(s => s.Id == id);
    public static ShapeStyle? ShapeStyle(this Styles styles, string? id) => styles.Shapes.FirstOrDefault(s => s.Id == id);

    public static Story ReplaceSlide(this Story story, string slideId, Func<Slide, Slide> change) => story with
    {
        Sections = [.. story.Sections.Select(section =>
            section.Slides.Any(s => s.Id == slideId)
                ? section with { Slides = [.. section.Slides.Select(s => s.Id == slideId ? change(s) : s)] }
                : section)],
    };

    /// <summary>
    /// Rebuilds the object list, applying <paramref name="change"/> at every depth. Returning null removes the object.
    /// Unchanged branches keep their identity, which change detection relies on.
    /// </summary>
    public static ImmutableArray<VisualObject> Rewrite(ImmutableArray<VisualObject> objects, Func<VisualObject, VisualObject?> change)
    {
        var result = ImmutableArray.CreateBuilder<VisualObject>(objects.Length);
        var changed = false;
        foreach (var item in objects)
        {
            var current = item;
            if (item is GroupObject group)
            {
                var children = Rewrite(group.Children, change);
                if (children != group.Children) current = group with { Children = children };
            }
            var next = change(current);
            changed |= !ReferenceEquals(next, item);
            if (next is not null) result.Add(next);
        }
        return changed ? result.ToImmutable() : objects;
    }
}

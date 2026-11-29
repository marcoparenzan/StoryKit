using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.Rules;

/// <summary>The commands that apply rules, with what could not be applied.</summary>
public sealed record RulePlan(ImmutableArray<ICommand> Commands, IReadOnlyList<string> Notes, int Objects);

/// <summary>
/// Applies the structured part of rules. The result is written into the objects, so a document shows the same without
/// evaluating anything again. The prompt of a rule is not interpreted here.
/// </summary>
public static class RuleEvaluator
{
    /// <param name="ruleIds">The rules to apply; all the enabled ones when null.</param>
    public static RulePlan Plan(Story story, IReadOnlyCollection<string>? ruleIds = null)
    {
        // More specific rules come last, so that they win.
        var rules = story.Rules
            .Where(r => r.Enabled && (ruleIds is null || ruleIds.Contains(r.Id)))
            .OrderBy(r => r.Scope)
            .ToList();
        var notes = new List<string>();
        var frames = new Dictionary<string, FrameChange>(StringComparer.Ordinal);
        var styles = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var rule in rules)
        {
            if (rule.Apply.IsEmpty)
            {
                notes.Add($"'{Label(rule)}' has no placement yet; its text is only a note.");
                continue;
            }
            foreach (var slide in SlidesOf(story, rule))
            {
                var objects = slide.Objects.Flatten().ToList();
                if (rule.WhenSlideHasRole is { Length: > 0 } needed && !objects.Any(o => HasRole(o, needed))) continue;
                foreach (var action in rule.Apply) Apply(story, slide, objects, action, frames, styles, notes);
            }
        }

        var commands = ImmutableArray.CreateBuilder<ICommand>();
        // Only real changes are issued, so applying twice does nothing the second time.
        var moved = frames.Values.Where(f => story.FindObject(f.Id) is { } found && (found.Object.Frame != f.Frame)).ToImmutableArray();
        if (!moved.IsEmpty) commands.Add(new SetFrames(moved));
        var restyled = styles
            .Where(s => story.FindObject(s.Key) is { } found && NeedsStyle(found.Object, s.Value))
            .GroupBy(s => s.Value, s => s.Key)
            .ToList();
        foreach (var group in restyled) commands.Add(new UseStyle([.. group], group.Key));

        var touched = moved.Select(m => m.Id).Union(restyled.SelectMany(g => g)).Count();
        return new RulePlan(commands.ToImmutable(), [.. notes.Distinct()], touched);
    }

    private static string Label(Rule rule) => string.IsNullOrWhiteSpace(rule.Prompt) ? rule.Id : rule.Prompt.Split('\n')[0];

    private static bool HasRole(VisualObject o, string role) => string.Equals(o.Semantics?.Role, role, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<Slide> SlidesOf(Story story, Rule rule) => rule.Scope switch
    {
        RuleScope.Section => story.Sections.Where(s => s.Id == rule.Target).SelectMany(s => s.Slides),
        RuleScope.Slide => story.Slides.Where(s => s.Id == rule.Target),
        _ => story.Slides,
    };

    private static void Apply(Story story, Slide slide, List<VisualObject> objects, RulePlacement action,
        Dictionary<string, FrameChange> frames, Dictionary<string, string> styles, List<string> notes)
    {
        var matches = objects.Where(o => HasRole(o, action.Role)).ToList();
        if (matches.Count == 0) return;

        if (action.X is not null || action.Y is not null || action.Width is not null || action.Height is not null)
        {
            var placeable = matches.Where(m => slide.Objects.Contains(m)).ToList();
            if (placeable.Count < matches.Count)
                notes.Add($"Objects inside groups were not moved ({action.Role} on '{slide.Title}').");
            // Several objects with the same role share the height of the area, one under the other.
            for (var i = 0; i < placeable.Count; i++)
            {
                var item = placeable[i];
                var frame = frames.TryGetValue(item.Id, out var earlier) ? earlier.Frame : item.Frame;
                var width = action.Width * slide.Size.Width ?? frame.Width;
                var height = action.Height * slide.Size.Height / placeable.Count ?? frame.Height;
                var x = action.X * slide.Size.Width ?? frame.X;
                var y = action.Y * slide.Size.Height is { } top ? top + i * height : frame.Y;
                frames[item.Id] = new FrameChange(item.Id, new Rect(Round(x), Round(y), Round(width), Round(height)), item.Rotation);
            }
        }

        if (action.Style is not { } style) return;
        foreach (var item in matches)
        {
            var compatible = item switch
            {
                TextObject or CodeObject => story.Styles.TextStyle(style) is not null,
                ShapeObject or LineObject or ImageObject or SlideObject => story.Styles.ShapeStyle(style) is not null,
                _ => false,
            };
            if (compatible) styles[item.Id] = style;
            else notes.Add($"Style '{style}' cannot be used by the {ObjectQuery.TypeOf(item)} with role {action.Role}.");
        }
    }

    private static double Round(double value) => Math.Round(value, 3);

    private static bool NeedsStyle(VisualObject o, string style) => o.Style != style || o switch
    {
        TextObject t => t.Props != TextProps.None,
        CodeObject c => c.Props != TextProps.None,
        ShapeObject s => s.Paint != Paint.None,
        LineObject l => l.Paint != Paint.None,
        ImageObject i => i.Paint != Paint.None,
        SlideObject s => s.Paint != Paint.None,
        _ => false,
    };
}

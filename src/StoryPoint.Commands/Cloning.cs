using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>Copies of objects and slides with new ids; references inside the copy follow the new ids.</summary>
public static class Cloner
{
    /// <param name="keepExternal">Ids outside the copied set that references may still point to.</param>
    public static ImmutableArray<VisualObject> Objects(ImmutableArray<VisualObject> objects, Func<string, bool> keepExternal, out IReadOnlyDictionary<string, string> ids)
    {
        var map = objects.Flatten().ToDictionary(o => o.Id, o => Ids.New("obj"), StringComparer.Ordinal);
        ids = map;
        string? Target(string id) => map.TryGetValue(id, out var copy) ? copy : keepExternal(id) ? id : null;

        VisualObject Copy(VisualObject o)
        {
            o = o with { Id = map[o.Id] };
            if (o.Semantics is { } semantics)
                o = o with
                {
                    Semantics = semantics with
                    {
                        Relations = [.. semantics.Relations.Select(r => (r.Type, Target: Target(r.Target)))
                            .Where(r => r.Target is not null).Select(r => new Relation(r.Type, r.Target!))],
                    },
                };
            return o switch
            {
                GroupObject g => g with { Children = [.. g.Children.Select(Copy)] },
                CodeObject { Run.Output: { } output } c => c with { Run = c.Run! with { Output = Target(output) } },
                _ => o,
            };
        }

        return [.. objects.Select(Copy)];
    }

    public static Slide Slide(Slide slide)
    {
        var objects = Objects(slide.Objects, _ => false, out var map);
        return slide with
        {
            Id = Ids.New("slide"),
            Objects = objects,
            Timeline = [.. slide.Timeline.Select(q => q with
            {
                Id = Ids.New("seq"),
                Steps = [.. q.Steps.Select(step => step with { Animations = [.. step.Animations.Select(a => a with { Target = map[a.Target] })] })],
            })],
        };
    }
}

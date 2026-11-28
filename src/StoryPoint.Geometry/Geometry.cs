using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Geometry;

public readonly record struct Vec(double X, double Y)
{
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);

    /// <summary>Rotation by degrees, clockwise on screen (y grows downwards).</summary>
    public Vec Rotate(double degrees)
    {
        var radians = degrees * Math.PI / 180;
        var (sin, cos) = Math.SinCos(radians);
        return new(X * cos - Y * sin, X * sin + Y * cos);
    }
}

/// <summary>The part of a selection frame being dragged.</summary>
public enum Handle { NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }

public enum AlignMode { Left, Center, Right, Top, Middle, Bottom }
public enum DistributeAxis { Horizontal, Vertical }

public static class Shapes
{
    public const double MinimumSize = 4;

    public static Vec Center(this Rect r) => new(r.CenterX, r.CenterY);

    public static ImmutableArray<Vec> Corners(Rect frame, double rotation)
    {
        var c = frame.Center();
        var (w, h) = (frame.Width / 2, frame.Height / 2);
        return [.. new Vec[] { new(-w, -h), new(w, -h), new(w, h), new(-w, h) }.Select(p => c + p.Rotate(rotation))];
    }

    /// <summary>The axis-aligned box that contains the rotated frame.</summary>
    public static Rect Bounds(Rect frame, double rotation) => rotation % 360 == 0 ? frame : Around(Corners(frame, rotation));

    public static Rect Bounds(VisualObject o) => Bounds(o.Frame, o.Rotation);

    private static Rect Around(IEnumerable<Vec> points)
    {
        var list = points.ToArray();
        var (x, y) = (list.Min(p => p.X), list.Min(p => p.Y));
        return new(x, y, list.Max(p => p.X) - x, list.Max(p => p.Y) - y);
    }

    public static Rect Union(IEnumerable<Rect> rects)
    {
        var list = rects.ToArray();
        if (list.Length == 0) return default;
        var (x, y) = (list.Min(r => r.X), list.Min(r => r.Y));
        return new(x, y, list.Max(r => r.Right) - x, list.Max(r => r.Bottom) - y);
    }

    public static bool Intersects(Rect a, Rect b) => a.X <= b.Right && b.X <= a.Right && a.Y <= b.Bottom && b.Y <= a.Bottom;

    public static Rect FromPoints(Vec a, Vec b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>
    /// New frame after dragging a handle of a possibly rotated object by <paramref name="delta"/> (slide coordinates).
    /// The opposite side or corner stays where it is on screen.
    /// </summary>
    public static Rect Resize(Rect frame, double rotation, Handle handle, Vec delta, bool keepAspect)
    {
        var local = delta.Rotate(-rotation);
        var (sx, sy) = Direction(handle);
        var width = frame.Width + sx * local.X;
        var height = frame.Height + sy * local.Y;

        if (keepAspect && frame.Width > 0 && frame.Height > 0)
        {
            var scale = sx == 0 ? height / frame.Height
                : sy == 0 ? width / frame.Width
                : Math.Max(width / frame.Width, height / frame.Height);
            scale = Math.Max(scale, Math.Max(MinimumSize / frame.Width, MinimumSize / frame.Height));
            (width, height) = (frame.Width * scale, frame.Height * scale);
        }
        // A frame that is already flat in one direction (a horizontal line) may stay flat.
        width = Math.Max(width, Math.Min(frame.Width, MinimumSize));
        height = Math.Max(height, Math.Min(frame.Height, MinimumSize));

        // The anchor is the point opposite to the handle; the centre moves so that the anchor does not.
        var oldAnchor = frame.Center() + new Vec(-sx * frame.Width / 2, -sy * frame.Height / 2).Rotate(rotation);
        var center = oldAnchor + new Vec(sx * width / 2, sy * height / 2).Rotate(rotation);
        return new(center.X - width / 2, center.Y - height / 2, width, height);
    }

    /// <summary>-1, 0 or 1 on each axis.</summary>
    public static (int X, int Y) Direction(Handle handle) => handle switch
    {
        Handle.NorthWest => (-1, -1), Handle.North => (0, -1), Handle.NorthEast => (1, -1), Handle.East => (1, 0),
        Handle.SouthEast => (1, 1), Handle.South => (0, 1), Handle.SouthWest => (-1, 1), _ => (-1, 0),
    };

    /// <summary>
    /// How far each item moves to be aligned. One item aligns to the slide; several align to their common box.
    /// </summary>
    public static IReadOnlyList<Vec> Align(IReadOnlyList<Rect> bounds, AlignMode mode, Size slide)
    {
        var target = bounds.Count == 1 ? new Rect(0, 0, slide.Width, slide.Height) : Union(bounds);
        return [.. bounds.Select(b => mode switch
        {
            AlignMode.Left => new Vec(target.X - b.X, 0),
            AlignMode.Center => new Vec(target.CenterX - b.CenterX, 0),
            AlignMode.Right => new Vec(target.Right - b.Right, 0),
            AlignMode.Top => new Vec(0, target.Y - b.Y),
            AlignMode.Middle => new Vec(0, target.CenterY - b.CenterY),
            _ => new Vec(0, target.Bottom - b.Bottom),
        })];
    }

    /// <summary>Equal gaps between three or more items; the first and the last stay.</summary>
    public static IReadOnlyList<Vec> Distribute(IReadOnlyList<Rect> bounds, DistributeAxis axis)
    {
        var moves = new Vec[bounds.Count];
        if (bounds.Count < 3) return moves;
        var horizontal = axis == DistributeAxis.Horizontal;
        double Start(Rect r) => horizontal ? r.X : r.Y;
        double Length(Rect r) => horizontal ? r.Width : r.Height;

        var order = Enumerable.Range(0, bounds.Count).OrderBy(i => Start(bounds[i]) + Length(bounds[i]) / 2).ToArray();
        var first = bounds[order[0]];
        var last = bounds[order[^1]];
        var free = Start(last) + Length(last) - Start(first) - bounds.Sum(Length);
        var gap = free / (bounds.Count - 1);
        var cursor = Start(first) + Length(first) + gap;
        foreach (var i in order[1..^1])
        {
            var d = cursor - Start(bounds[i]);
            moves[i] = horizontal ? new Vec(d, 0) : new Vec(0, d);
            cursor += Length(bounds[i]) + gap;
        }
        return moves;
    }
}

/// <summary>A line shown while an object is aligned with something.</summary>
public readonly record struct Guide(bool Vertical, double Position);

/// <summary>Snaps a moving box to the edges and centres of the slide and of the other objects.</summary>
public sealed class Snapper
{
    private readonly double[] vertical;
    private readonly double[] horizontal;

    public Snapper(Size slide, IEnumerable<Rect> others)
    {
        var rects = others.Append(new Rect(0, 0, slide.Width, slide.Height)).ToArray();
        vertical = [.. rects.SelectMany(r => new[] { r.X, r.CenterX, r.Right }).Distinct()];
        horizontal = [.. rects.SelectMany(r => new[] { r.Y, r.CenterY, r.Bottom }).Distinct()];
    }

    /// <summary>The correction to add to a movement so that <paramref name="moving"/> lands on the nearest lines.</summary>
    public (Vec Correction, ImmutableArray<Guide> Guides) Snap(Rect moving, double tolerance)
    {
        var guides = ImmutableArray.CreateBuilder<Guide>();
        var x = Nearest([moving.X, moving.CenterX, moving.Right], vertical, tolerance);
        var y = Nearest([moving.Y, moving.CenterY, moving.Bottom], horizontal, tolerance);
        if (x is { } vx) guides.Add(new Guide(true, vx.Line));
        if (y is { } hy) guides.Add(new Guide(false, hy.Line));
        return (new Vec(x?.Delta ?? 0, y?.Delta ?? 0), guides.ToImmutable());
    }

    /// <summary>Snaps one coordinate, used while resizing.</summary>
    public (double Value, Guide? Guide) SnapValue(double value, bool isVertical, double tolerance) =>
        Nearest([value], isVertical ? vertical : horizontal, tolerance) is { } found
            ? (found.Line, new Guide(isVertical, found.Line))
            : (value, null);

    private static (double Delta, double Line)? Nearest(ReadOnlySpan<double> points, double[] lines, double tolerance)
    {
        (double Delta, double Line)? best = null;
        foreach (var point in points)
            foreach (var line in lines)
                if (Math.Abs(line - point) <= tolerance && (best is not { } b || Math.Abs(line - point) < Math.Abs(b.Delta)))
                    best = (line - point, line);
        return best;
    }
}

using System.Collections.Concurrent;
using System.Collections.Immutable;
using SkiaSharp;
using StoryPoint.Layout;
using StoryPoint.Model;
using StoryPoint.Rendering;
using StoryPoint.Text;

namespace StoryPoint.Export.Pdf;

/// <summary>
/// Writes the page view as a PDF: the same layout and the same display lists, with the same fonts and shaping. The
/// result is static: no interaction, no animation, no code execution, no descriptions or notes.
/// </summary>
public sealed class PdfExporter(PageRenderer pages, FontLibrary fonts) : IPdfExporter, IDisposable
{
    private readonly ConcurrentDictionary<string, SKTypeface> typefaces = new(StringComparer.Ordinal);

    public PdfResult Export(Story story, Func<string, ImmutableArray<byte>?> content)
    {
        var layout = PageLayoutEngine.Layout(story);
        var warnings = layout.Warnings.Select(w => w.Message).ToList();
        if (layout.Pages.IsEmpty)
            throw new InvalidOperationException(warnings.Count > 0 ? warnings[0] : "There is no slide to export.");

        using var images = new ImageSet(story, content, warnings);
        using var memory = new MemoryStream();
        using (var stream = new SKManagedWStream(memory))
        {
            var metadata = new SKDocumentPdfMetadata { Title = story.Metadata.Title, Creator = "StoryPoint", Producer = "StoryPoint" };
            using var document = SKDocument.CreatePdf(stream, metadata)
                ?? throw new InvalidOperationException("The PDF writer could not be started.");
            foreach (var page in layout.Pages)
            {
                var render = pages.Render(story, layout, page, content);
                var canvas = document.BeginPage((float)render.Size.Width, (float)render.Size.Height);
                foreach (var node in render.Background) Draw(canvas, node, images);
                foreach (var node in render.Slides) Draw(canvas, node, images);
                document.EndPage();
            }
            document.Close();
        }
        return new PdfResult(memory.ToArray(), layout.Pages.Length, [.. warnings.Distinct()]);
    }

    private void Draw(SKCanvas canvas, Node node, ImageSet images)
    {
        switch (node)
        {
            case GroupNode group:
                Group(canvas, group, images);
                break;
            case RectNode r:
                Paint(r.Fill, r.Stroke, paint =>
                {
                    if (r.Radius > 0) canvas.DrawRoundRect(Rect(r.Frame), (float)r.Radius, (float)r.Radius, paint);
                    else canvas.DrawRect(Rect(r.Frame), paint);
                });
                break;
            case EllipseNode e:
                Paint(e.Fill, e.Stroke, paint => canvas.DrawOval(Rect(e.Frame), paint));
                break;
            case PolygonNode p when p.Points.Length > 1:
                using (var builder = new SKPathBuilder())
                {
                    builder.AddPoly([.. p.Points.Select(v => new SKPoint((float)v.X, (float)v.Y))], close: true);
                    using var path = builder.Detach();
                    Paint(p.Fill, p.Stroke, paint => canvas.DrawPath(path, paint));
                }
                break;
            case LineNode l:
                Paint(null, l.Stroke, paint => canvas.DrawLine((float)l.From.X, (float)l.From.Y, (float)l.To.X, (float)l.To.Y, paint));
                break;
            case ImageNode i when images.Get(i.ResourceId) is { } image:
                using (var paint = new SKPaint { IsAntialias = true })
                    canvas.DrawImage(image, Rect(i.Frame), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
                break;
            case TextNode t:
                Text(canvas, t);
                break;
            // Hit areas exist only for the editor.
        }
    }

    private void Group(SKCanvas canvas, GroupNode g, ImageSet images)
    {
        if (g.Opacity <= 0) return;
        canvas.Save();
        canvas.Translate((float)g.X, (float)g.Y);
        if (g.Rotation != 0) canvas.RotateDegrees((float)g.Rotation, (float)g.Pivot.X, (float)g.Pivot.Y);
        if (g.Scale != 1) canvas.Scale((float)g.Scale);
        if (g.Clip is { } clip)
        {
            if (g.ClipRadius > 0)
            {
                using var rounded = new SKRoundRect(Rect(clip), (float)g.ClipRadius);
                canvas.ClipRoundRect(rounded, SKClipOperation.Intersect, antialias: true);
            }
            else canvas.ClipRect(Rect(clip), SKClipOperation.Intersect, antialias: true);
        }
        if (g.Opacity < 1)
        {
            // The group is faded as a whole, so its parts do not show through each other.
            using var layer = new SKPaint { Color = SKColors.Black.WithAlpha((byte)Math.Round(g.Opacity * 255)) };
            canvas.SaveLayer(layer);
        }
        foreach (var child in g.Children) Draw(canvas, child, images);
        if (g.Opacity < 1) canvas.Restore();
        canvas.Restore();
    }

    private static SKRect Rect(Model.Rect r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    /// <summary>#RRGGBB or #RRGGBBAA; null for no color or a fully transparent one.</summary>
    private static SKColor? Color(string? value)
    {
        if (value is not { Length: 7 or 9 } || value[0] != '#') return null;
        byte Part(int at) => Convert.ToByte(value.Substring(at, 2), 16);
        var alpha = value.Length == 9 ? Part(7) : (byte)255;
        return alpha == 0 ? null : new SKColor(Part(1), Part(3), Part(5), alpha);
    }

    private static void Paint(string? fill, Stroke? stroke, Action<SKPaint> draw)
    {
        if (Color(fill) is { } inside)
        {
            using var paint = new SKPaint { Color = inside, Style = SKPaintStyle.Fill, IsAntialias = true };
            draw(paint);
        }
        if (stroke is null || Color(stroke.Color) is not { } line || stroke.Width <= 0) return;
        var width = (float)stroke.Width;
        using var pen = new SKPaint { Color = line, Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true };
        // The same dash lengths as the screen.
        using var dash = stroke.Dash switch
        {
            DashStyle.Dashed => SKPathEffect.CreateDash([width * 4, width * 2], 0),
            DashStyle.Dotted => SKPathEffect.CreateDash([width, width * 1.5f], 0),
            _ => null,
        };
        pen.PathEffect = dash;
        draw(pen);
    }

    private void Text(SKCanvas canvas, TextNode t)
    {
        if (Color(t.Color) is not { } color) return;
        var face = fonts.Face(t.Family, t.Bold, t.Italic);
        var glyphs = face.Shape(t.Text, t.Size);
        if (glyphs.IsEmpty) return;
        var typeface = typefaces.GetOrAdd(face.FileName, file =>
            SKTypeface.FromFile(Path.Combine(fonts.Folder, file)) ?? throw new InvalidOperationException($"The font '{file}' could not be loaded."));

        // No hinting: positions must be those of the design, at any scale.
        using var font = new SKFont(typeface, (float)t.Size) { Subpixel = true, Hinting = SKFontHinting.None, LinearMetrics = true };
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, glyphs.Length);
        var indices = new ushort[glyphs.Length];
        var positions = new SKPoint[glyphs.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            indices[i] = glyphs[i].Index;
            positions[i] = new SKPoint((float)glyphs[i].X, (float)glyphs[i].Y);
        }
        run.SetGlyphs(indices);
        run.SetPositions(positions);
        using var blob = builder.Build();
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(blob, (float)t.X, (float)t.Baseline, paint);
    }

    /// <summary>Larger pictures are refused: a small file can describe an enormous image.</summary>
    private const long MaxImagePixels = 64_000_000;

    /// <summary>The images of one export, checked and decoded once.</summary>
    private sealed class ImageSet(Story story, Func<string, ImmutableArray<byte>?> content, List<string> warnings) : IDisposable
    {
        private readonly Dictionary<string, SKImage?> images = new(StringComparer.Ordinal);

        public SKImage? Get(string id)
        {
            if (images.TryGetValue(id, out var found)) return found;
            var image = content(id) is { } bytes ? Decode(bytes) : null;
            if (image is null)
                warnings.Add($"The image '{story.Resources.FirstOrDefault(r => r.Id == id)?.Path ?? id}' is damaged, too large or of an unsupported type; it was not included.");
            return images[id] = image;
        }

        /// <summary>
        /// The whole picture is decoded here and only the pixels reach the canvas. With SkiaSharp 4.158, writing an
        /// image that is decoded later into a PDF ends the process, for damaged files and for valid ones.
        /// </summary>
        private static SKImage? Decode(ImmutableArray<byte> bytes)
        {
            using var data = SKData.CreateCopy(bytes.AsSpan());
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0
                || (long)codec.Info.Width * codec.Info.Height > MaxImagePixels) return null;
            using var pixels = new SKBitmap(codec.Info.WithColorType(SKImageInfo.PlatformColorType).WithAlphaType(SKAlphaType.Premul));
            if (codec.GetPixels(pixels.Info, pixels.GetPixels()) != SKCodecResult.Success) return null;
            pixels.SetImmutable();
            return SKImage.FromBitmap(pixels);
        }

        public void Dispose()
        {
            foreach (var image in images.Values) image?.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var typeface in typefaces.Values) typeface.Dispose();
    }
}

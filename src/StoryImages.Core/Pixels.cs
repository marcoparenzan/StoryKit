using SkiaSharp;

namespace StoryImages;

/// <summary>What can be seen about a picture without any model.</summary>
/// <param name="White">The background is white: at least three of the corners are.</param>
/// <param name="TouchesEdges">The sides of the picture that the drawing reaches: something may be cut off there.</param>
public sealed record PictureFacts(int Width, int Height, bool White, IReadOnlyList<string> TouchesEdges);

/// <summary>Work on the pixels of pictures.</summary>
public static class Pixels
{
    private const long MaxPixels = 40_000_000;
    private const byte Light = 235;

    private static SKBitmap? Decode(ReadOnlySpan<byte> bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        // A small file can describe an enormous picture.
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
        var bitmap = new SKBitmap(codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success) return bitmap;
        bitmap.Dispose();
        return null;
    }

    private static byte[] Png(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static (int Width, int Height)? Size(ReadOnlySpan<byte> bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        return codec is null ? null : (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>The shape a model should draw for a wanted size.</summary>
    public static ImageShape ShapeFor(int width, int height) => ((double)width / height) switch
    {
        > 1.15 => ImageShape.Landscape,
        < 0.87 => ImageShape.Portrait,
        _ => ImageShape.Square,
    };

    /// <summary>
    /// The picture as a PNG of exactly the wanted size: scaled to fit and centred, the rest filled with the color of its
    /// corner, so that nothing is cut or stretched. Null when it is not a picture.
    /// </summary>
    public static byte[]? Fit(ReadOnlySpan<byte> bytes, int width, int height)
    {
        using var source = Decode(bytes);
        if (source is null) return null;
        if (source.Width == width && source.Height == height) return Png(source);
        using var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        {
            canvas.Clear(source.GetPixel(0, 0));
            var scale = Math.Min((float)width / source.Width, (float)height / source.Height);
            var (w, h) = (source.Width * scale, source.Height * scale);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, SKRect.Create((width - w) / 2, (height - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        return Png(result);
    }

    /// <summary>A small copy for lists; null when it is not a picture.</summary>
    public static byte[]? Thumbnail(ReadOnlySpan<byte> bytes, int side = 220)
    {
        if (Size(bytes) is not var (w, h) || w <= 0 || h <= 0) return null;
        var scale = Math.Min(1.0, (double)side / Math.Max(w, h));
        return Fit(bytes, Math.Max((int)Math.Round(w * scale), 1), Math.Max((int)Math.Round(h * scale), 1));
    }

    public static PictureFacts? Look(ReadOnlySpan<byte> bytes)
    {
        using var picture = Decode(bytes);
        if (picture is null) return null;
        var (w, h) = (picture.Width, picture.Height);
        bool IsLight(int x, int y)
        {
            var c = picture.GetPixel(x, y);
            return c.Alpha < 16 || (c.Red >= Light && c.Green >= Light && c.Blue >= Light);
        }
        // One corner may be covered by a drawing that is cut off there.
        var white = new[] { IsLight(0, 0), IsLight(w - 1, 0), IsLight(0, h - 1), IsLight(w - 1, h - 1) }.Count(light => light) >= 3;
        var touched = new List<string>();
        if (white)
        {
            // A few stray pixels are not a drawing.
            bool Drawn(int length, Func<int, (int X, int Y)> at)
            {
                var dark = 0;
                for (var i = 0; i < length; i++)
                {
                    var (x, y) = at(i);
                    if (!IsLight(x, y)) dark++;
                }
                return dark > Math.Max(length / 200, 2);
            }
            if (Drawn(w, i => (i, 0))) touched.Add("top");
            if (Drawn(h, i => (w - 1, i))) touched.Add("right");
            if (Drawn(w, i => (i, h - 1))) touched.Add("bottom");
            if (Drawn(h, i => (0, i))) touched.Add("left");
        }
        return new PictureFacts(w, h, white, touched);
    }

    /// <summary>A sheet of the given pictures with their names, drawn from the files themselves.</summary>
    /// <param name="font">A font file for the names.</param>
    public static byte[] IndexSheet(string title, IReadOnlyList<(string Name, byte[] Bytes)> pictures, string? font, int columns = 5)
    {
        const int Cell = 320, Label = 34, Margin = 16, Head = 56;
        columns = Math.Clamp(Math.Min(columns, Math.Max(pictures.Count, 1)), 1, 10);
        var rows = Math.Max((pictures.Count + columns - 1) / columns, 1);
        var info = new SKImageInfo(columns * (Cell + Margin) + Margin, Head + rows * (Cell + Label + Margin) + Margin, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var sheet = new SKBitmap(info);
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(new SKColor(0xF1, 0xF5, 0xF9));
            using var typeface = font is not null && File.Exists(font) ? SKTypeface.FromFile(font) : null;
            using var big = new SKFont(typeface ?? SKTypeface.Default, 26);
            using var small = new SKFont(typeface ?? SKTypeface.Default, 16);
            using var ink = new SKPaint { Color = new SKColor(0x1B, 0x1F, 0x24), IsAntialias = true };
            using var paper = new SKPaint { Color = SKColors.White };
            canvas.DrawText(title, Margin, 38, SKTextAlign.Left, big, ink);
            for (var i = 0; i < pictures.Count; i++)
            {
                var x = Margin + i % columns * (Cell + Margin);
                var y = Head + i / columns * (Cell + Label + Margin);
                canvas.DrawRect(SKRect.Create(x, y, Cell, Cell + Label), paper);
                using var picture = Decode(pictures[i].Bytes);
                if (picture is not null)
                {
                    var scale = Math.Min((float)Cell / picture.Width, (float)Cell / picture.Height);
                    var (w, h) = (picture.Width * scale, picture.Height * scale);
                    using var image = SKImage.FromBitmap(picture);
                    canvas.DrawImage(image, SKRect.Create(x + (Cell - w) / 2, y + (Cell - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
                }
                canvas.DrawText(pictures[i].Name, x + Cell / 2f, y + Cell + 22, SKTextAlign.Center, small, ink);
            }
        }
        return Png(sheet);
    }

    /// <summary>
    /// Sprite sheets of the pictures, in reading order: each picture is scaled to fit its cell and centred, nothing cut
    /// or stretched; empty cells stay transparent. As many sheets as needed.
    /// </summary>
    public static IEnumerable<byte[]> SpriteSheets(IReadOnlyList<byte[]> pictures, int width, int height, int cellWidth, int cellHeight)
    {
        var (columns, rows) = (width / cellWidth, height / cellHeight);
        if (columns < 1 || rows < 1) throw new ArgumentException("A cell is larger than the sheet.");
        foreach (var page in pictures.Chunk(columns * rows))
        {
            using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(sheet))
            {
                canvas.Clear(SKColors.Transparent);
                for (var i = 0; i < page.Length; i++)
                {
                    using var picture = Decode(page[i]);
                    if (picture is null) continue;
                    var scale = Math.Min((float)cellWidth / picture.Width, (float)cellHeight / picture.Height);
                    var (w, h) = (picture.Width * scale, picture.Height * scale);
                    using var image = SKImage.FromBitmap(picture);
                    canvas.DrawImage(image, SKRect.Create(i % columns * cellWidth + (cellWidth - w) / 2, i / columns * cellHeight + (cellHeight - h) / 2, w, h),
                        new SKSamplingOptions(SKCubicResampler.Mitchell));
                }
            }
            yield return Png(sheet);
        }
    }
}

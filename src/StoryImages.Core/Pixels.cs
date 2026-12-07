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

    /// <summary>
    /// The picture redrawn in large pixels: reduced so that its longer side has <paramref name="grid"/> of them and
    /// enlarged again without smoothing. Pictures treated so have the same grain.
    /// </summary>
    public static byte[]? Blocks(ReadOnlySpan<byte> bytes, int grid)
    {
        using var source = Decode(bytes);
        if (source is null) return null;
        var side = Math.Max(source.Width, source.Height);
        if (grid <= 0 || grid >= side) return Png(source);
        var info = new SKImageInfo(Math.Max(source.Width * grid / side, 1), Math.Max(source.Height * grid / side, 1), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var small = new SKBitmap(info);
        using (var canvas = new SKCanvas(small))
        {
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using var result = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        {
            using var image = SKImage.FromBitmap(small);
            canvas.DrawImage(image, SKRect.Create(source.Width, source.Height), new SKSamplingOptions(SKFilterMode.Nearest));
        }
        return Png(result);
    }

    /// <summary>The middle of the picture with the proportions asked, nothing stretched; more is kept at the bottom.</summary>
    public static byte[]? Cover(ReadOnlySpan<byte> bytes, double aspect)
    {
        using var source = Decode(bytes);
        if (source is null || aspect <= 0) return null;
        var inside = InsideMargins(source);
        var width = Math.Min(inside.Width, (int)Math.Round(inside.Height * aspect));
        var height = Math.Min(inside.Height, (int)Math.Round(inside.Width / aspect));
        if (width == source.Width && height == source.Height) return Png(source);
        using var part = new SKBitmap();
        return source.ExtractSubset(part, SKRectI.Create(inside.Left + (inside.Width - width) / 2, inside.Top + (int)((inside.Height - height) * 0.6), width, height))
            ? Png(part)
            : null;
    }

    // A scene is sometimes drawn with a light frame around it: the lines that are almost all light are left out, up to
    // an eighth of each side.
    private static SKRectI InsideMargins(SKBitmap picture)
    {
        var (width, height) = (picture.Width, picture.Height);
        var pixels = picture.Pixels;
        bool Light(SKColor c) => c.Alpha < 16 || (c.Red >= 228 && c.Green >= 228 && c.Blue >= 215);
        bool Blank(int start, int step, int count)
        {
            var other = 0;
            for (var i = 0; i < count; i++)
                if (!Light(pixels[start + i * step])) other++;
            return other <= count / 50;
        }
        int left = 0, top = 0, right = width, bottom = height;
        while (left < width / 8 && Blank(left, width, height)) left++;
        while (width - right < width / 8 && Blank(right - 1, width, height)) right--;
        while (top < height / 8 && Blank(top * width, 1, width)) top++;
        while (height - bottom < height / 8 && Blank((bottom - 1) * width, 1, width)) bottom--;
        return new SKRectI(left, top, right, bottom);
    }

    /// <summary>
    /// The drawing without its plain background, which becomes transparent from the edges inwards, and trimmed to what
    /// is left. A picture whose corners are not of one colour, such as a scene, is returned as it is.
    /// </summary>
    public static byte[]? CutOut(ReadOnlySpan<byte> bytes, int tolerance = 24)
    {
        using var source = Decode(bytes);
        if (source is null) return null;
        var (width, height) = (source.Width, source.Height);
        var pixels = source.Pixels;
        var corners = new[] { pixels[0], pixels[width - 1], pixels[(height - 1) * width], pixels[^1] };
        bool Alike(SKColor a, SKColor b) => (a.Alpha < 16 && b.Alpha < 16) || (Math.Abs(a.Red - b.Red) <= tolerance
            && Math.Abs(a.Green - b.Green) <= tolerance && Math.Abs(a.Blue - b.Blue) <= tolerance);
        // One corner may be covered by the drawing.
        var plain = corners.Where(c => corners.Count(other => Alike(c, other)) >= 3).ToList();
        if (plain.Count == 0) return Png(source);
        var paper = plain[0];
        bool IsPaper(SKColor c) => c.Alpha < 16 || Alike(c, paper);

        var seen = new bool[pixels.Length];
        var open = new Stack<int>();
        void Reach(int i)
        {
            if (seen[i] || !IsPaper(pixels[i])) return;
            seen[i] = true;
            open.Push(i);
        }
        for (var x = 0; x < width; x++)
        {
            Reach(x);
            Reach((height - 1) * width + x);
        }
        for (var y = 0; y < height; y++)
        {
            Reach(y * width);
            Reach(y * width + width - 1);
        }
        while (open.TryPop(out var i))
        {
            var (x, y) = (i % width, i / width);
            if (x > 0) Reach(i - 1);
            if (x < width - 1) Reach(i + 1);
            if (y > 0) Reach(i - width);
            if (y < height - 1) Reach(i + width);
        }

        int left = width, top = height, right = -1, bottom = -1;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (seen[i])
            {
                pixels[i] = SKColors.Transparent;
                continue;
            }
            var (x, y) = (i % width, i / width);
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        if (right < 0) return Png(source);
        using var cut = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        cut.Pixels = pixels;
        using var trimmed = new SKBitmap();
        return cut.ExtractSubset(trimmed, new SKRectI(left, top, right + 1, bottom + 1)) ? Png(trimmed) : Png(cut);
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

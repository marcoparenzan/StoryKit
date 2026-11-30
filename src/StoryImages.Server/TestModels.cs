using Microsoft.Extensions.AI;
using SkiaSharp;

namespace StoryImages.Server;

/// <summary>
/// Answers without any model, for the browser check: it says back what it received and asks for a picture. Used only in
/// development, when <c>StoryImages:TestModels</c> is true.
/// </summary>
internal sealed class TestAssistant : IAssistant
{
    public string? Unavailable => null;
    public string Name => "test assistant";

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var last = conversation[^1];
        var answer = $"Test answer to: {last.Text}\nFiles received: {last.Files.Length}.";
        foreach (var word in answer.Split(' '))
        {
            events?.Invoke(new ReplyText(word + " "));
            await Task.Delay(40, cancellationToken);
        }
        async Task Call(string tool, AIFunctionArguments arguments) =>
            await tools.OfType<AIFunction>().Single(t => t.Name == tool).InvokeAsync(arguments, cancellationToken);
        await Call("request_picture", new() { ["pose"] = "Waves", ["description"] = "Waving with the right hand." });
        await Call("propose_similar_set", new() { ["name"] = "Colleague", ["description"] = "A colleague in the same style." });
        return new AssistantReply(answer, 100, 20);
    }
}

/// <summary>Draws a simple figure, saying how many references it was given. For the browser check only.</summary>
internal sealed class TestImageMaker : IImageMaker
{
    public string? Unavailable => null;
    public string Name => "test image model";

    public async Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken)
    {
        await Task.Delay(900, cancellationToken);
        var (w, h) = shape switch { ImageShape.Landscape => (1536, 1024), ImageShape.Portrait => (1024, 1536), _ => (1024, 1024) };
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawCircle(w / 2f, h * 0.28f, h * 0.12f, ink);
            canvas.DrawRect(SKRect.Create(w * 0.4f, h * 0.42f, w * 0.2f, h * 0.4f), ink);
            // One dot for each reference received.
            for (var i = 0; i < references.Count; i++) canvas.DrawCircle(w * 0.12f + i * 90, h * 0.9f, 30, ink);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

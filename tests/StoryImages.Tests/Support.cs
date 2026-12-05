using Microsoft.Extensions.AI;
using SkiaSharp;

namespace StoryImages.Tests;

internal static class Support
{
    public static string NewFolder()
    {
        var path = Path.Combine(Path.Combine(AppContext.BaseDirectory, "scratch", "storyimages-tests"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A white picture with a black rectangle, given as fractions of the picture.</summary>
    public static byte[] Picture(int width = 64, int height = 64, float left = 0.25f, float top = 0.25f, float right = 0.75f, float bottom = 0.75f,
        SKColor? paper = null)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(paper ?? SKColors.White);
            using var ink = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(new SKRect(width * left, height * top, width * right, height * bottom), ink);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>A folder of pictures made earlier, in the shape of the owner's.</summary>
    public static string Source()
    {
        var root = NewFolder();
        void Write(string file, byte[] bytes)
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        void Text(string file, string text) => Write(file, System.Text.Encoding.UTF8.GetBytes(text));
        Write("sheet.png", Picture());
        Write("poses/marco/v5/marco-saluta.png", Picture());
        Write("poses/marco/v5/marco-in-piedi-neutro.png", Picture(80, 80));
        Write("poses/marco/marco-spritesheet-01.png", Picture());
        Text("poses/marco/POSES.md", "# Marco\n\n- [x] in-piedi-neutro\n- [x] saluta\n- [ ] pensa\n- [ ] al-computer — da fare\n");
        Write("poses/piero-angela/v5/piero-angela-in-piedi-neutro.png", Picture());
        Directory.CreateDirectory(Path.Combine(root, "poses", "empty"));
        Text("poses/POSE-CATALOG.md", "# Catalogo\n\n## Altro\n\ntesto\n\n## Regole di produzione\n\nInchiostro in bianco e nero, retini.\n\n## Fine\n\nno\n");
        return root;
    }

    public static (ImagesController Images, FakeAssistant Assistant, FakeMaker Maker) Window(string? library = null, DocumentLocks? locks = null)
    {
        var assistant = new FakeAssistant();
        var maker = new FakeMaker();
        return (new ImagesController(new ImageLibrary(library ?? NewFolder()), new SetAssistant(assistant), maker, locks), assistant, maker);
    }

    /// <summary>The names, sizes and times of every file of a folder.</summary>
    public static string[] Snapshot(string folder) =>
    [
        .. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => $"{Path.GetRelativePath(folder, p)} {(File.Exists(p) ? new FileInfo(p).Length : -1)} {File.GetLastWriteTimeUtc(p):O}"),
    ];
}

internal sealed class FakeAssistant : IAssistant
{
    public sealed record Request(string Instructions, IReadOnlyList<ChatTurn> Conversation, IReadOnlyList<AITool> Tools);

    public List<Request> Requests { get; } = [];
    public string? Unavailable { get; set; }
    public string Name => "fake assistant";
    public Func<Request, CancellationToken, Task<string>> Answer { get; set; } = (_, _) => Task.FromResult("An answer.");

    public async Task<AssistantReply> ReplyAsync(string instructions, IReadOnlyList<ChatTurn> conversation, IReadOnlyList<AITool> tools,
        Action<ReplyEvent>? events, CancellationToken cancellationToken)
    {
        var request = new Request(instructions, conversation, tools);
        Requests.Add(request);
        return new AssistantReply(await Answer(request, cancellationToken));
    }

    public static async Task<string> Call(Request request, string tool, Dictionary<string, object?> values, CancellationToken cancellationToken)
    {
        var arguments = new AIFunctionArguments();
        foreach (var (name, value) in values) arguments[name] = value;
        return (await request.Tools.OfType<AIFunction>().Single(t => t.Name == tool).InvokeAsync(arguments, cancellationToken))?.ToString() ?? "";
    }
}

internal sealed class FakeMaker : IImageMaker
{
    public sealed record Request(string Prompt, ImageShape Shape, IReadOnlyList<ReferenceImage> References);

    public List<Request> Requests { get; } = [];
    public string? Unavailable { get; set; }
    public string Name => "fake image model";
    public Func<int, CancellationToken, Task<byte[]>> Answer { get; set; } = (_, _) => Task.FromResult(Support.Picture(96, 64));

    public Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken)
    {
        Requests.Add(new Request(prompt, shape, references));
        return Answer(Requests.Count - 1, cancellationToken);
    }
}

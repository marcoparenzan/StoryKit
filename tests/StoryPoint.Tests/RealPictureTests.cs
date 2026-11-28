using Microsoft.Extensions.Configuration;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;

namespace StoryPoint.Tests;

/// <summary>
/// One picture from the real image service, at low quality. Skipped unless <c>STORYPOINT_IMAGE_CONFIG</c> names a
/// JSON file with an <c>AzureAIFoundry</c> section that has an <c>ImageModelId</c>; <b>it costs money</b>.
/// </summary>
public class RealPictureTests
{
    private const string Variable = "STORYPOINT_IMAGE_CONFIG";

    [Fact]
    public async Task One_picture_is_drawn()
    {
        var file = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrEmpty(file), $"Set {Variable} to run it (it costs money).");
        var configuration = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file!))
            .AddInMemoryCollection([KeyValuePair.Create("AzureAIFoundry:ImageQuality", (string?)"low")]).Build();
        var generator = FoundryImages.Create(configuration);
        Assert.Null(generator.Unavailable);

        var picture = await generator.GenerateAsync(
            "A single comic panel: an old home computer on a desk in a cellar, its screen lighting up. Black and white ink, no text.",
            PictureShape.Landscape, TestContext.Current.CancellationToken);

        var info = ImageInfo.Read(picture.Bytes);
        Assert.NotNull(info);
        var folder = TestData.NewTemporaryFolder();
        var saved = Path.Combine(folder, "picture." + info.MediaType[(info.MediaType.IndexOf('/') + 1)..]);
        await File.WriteAllBytesAsync(saved, picture.Bytes, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine($"{generator.Name}: {info.Width}x{info.Height}, {picture.Bytes.Length} bytes, saved as {saved}");
    }
}

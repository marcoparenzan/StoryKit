using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Text;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>An image service that answers what the test prepared.</summary>
internal sealed class FakeImages : IPictureGenerator
{
    public static byte[] Png => File.ReadAllBytes(Path.Combine(TestData.SampleFolder, "resources", "images", "pixel.png"));

    public List<(string Prompt, PictureShape Shape)> Requests { get; } = [];
    public Func<int, CancellationToken, Task<GeneratedPicture>> Answer { get; set; } = (_, _) => Task.FromResult(new GeneratedPicture(Png, 0));
    public string? Unavailable { get; set; }
    public string Name => "image-model";

    public Task<GeneratedPicture> GenerateAsync(string prompt, PictureShape shape, CancellationToken cancellationToken)
    {
        Requests.Add((prompt, shape));
        return Answer(Requests.Count, cancellationToken);
    }
}

public class PictureTests
{
    private readonly FakeImages images = new();
    private string first = "";
    private string second = "";

    /// <summary>An editor with two slides and an assistant that proposes pictures for them.</summary>
    private async Task<(EditorController Editor, ScriptedModel Model)> Proposed(Func<object[]>? proposals = null)
    {
        var model = new ScriptedModel((_, round) => Task.FromResult<AIContent[]>(round % 2 == 0
            ? [ScriptedModel.Call("request_pictures", new
            {
                pictures = proposals?.Invoke() ?? new object[] { new { SlideId = first, Prompt = "A hero" }, new { SlideId = second, Prompt = "The same hero, later" } },
                style = "Black and white comic",
            })]
            : [new TextContent("Press the button to draw them.")]));
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()),
            assistant: new AssistantTurn(new AgentAssistant(model, "scripted"), [FontLibrary.Sans], pictures: images), pictures: images);
        first = editor.Slide.Id;
        editor.AddSlide();
        second = editor.Slide.Id;
        editor.Execute("tall", new ResizeSlide(second, new Size(360, 960), ResizeMode.Keep));
        await editor.AskAsync("Draw the story");
        return (editor, model);
    }

    private static ImageObject[] Pictures(EditorController editor, string slide) =>
        [.. editor.Session.Story.FindSlide(slide)!.Objects.OfType<ImageObject>()];

    [Fact]
    public async Task Asking_proposes_pictures_and_draws_nothing()
    {
        var (editor, model) = await Proposed();

        Assert.Empty(images.Requests);
        var entry = editor.Chat[^1];
        Assert.Equal([first, second], entry.Pictures.Select(p => p.SlideId));
        Assert.Equal("A hero\n\nStyle: Black and white comic", entry.Pictures[0].Prompt);
        Assert.Contains(model.Options!.Tools!, t => t.Name == "request_pictures");
        Assert.Empty(Pictures(editor, first));
    }

    [Fact]
    public async Task Drawing_places_each_picture_behind_the_slide_content_as_its_own_step()
    {
        var (editor, _) = await Proposed();
        editor.ShowSlide(first);
        editor.InsertText();
        var version = editor.Session.Version;

        await editor.DrawPictures(editor.Chat[^1]);

        Assert.Equal([PictureShape.Landscape, PictureShape.Portrait], images.Requests.Select(r => r.Shape));
        var slide = editor.Session.Story.FindSlide(first)!;
        var picture = Assert.IsType<ImageObject>(slide.Objects[0]);
        Assert.IsType<TextObject>(slide.Objects[^1]);
        // A square answer on a wide slide: as tall as the slide, in the middle.
        Assert.Equal(new Rect(210, 0, 540, 540), picture.Frame);
        Assert.Equal(("illustration", EditorController.GeneratedTag), (picture.Semantics!.Role, picture.Semantics.Tags.Single()));
        Assert.Equal(version + 2, editor.Session.Version);
        Assert.Empty(editor.Chat[^1].Pictures);
        Assert.Equal("2 of 2 picture(s) added.", editor.Chat[^1].PictureReport);
        Assert.NotNull(editor.Session.Content(picture.Resource));
        editor.Undo();
        Assert.Empty(Pictures(editor, second));
        Assert.Single(Pictures(editor, first));
    }

    [Fact]
    public async Task Drawing_a_slide_again_replaces_the_picture_made_before_and_keeps_those_of_the_user()
    {
        var (editor, _) = await Proposed();
        var proposal = editor.Chat[^1];
        await editor.DrawPictures(proposal);
        editor.ShowSlide(first);
        editor.InsertImage(FakeImages.Png, "mine.png");
        var made = Pictures(editor, first).Single(p => p.Semantics is not null).Id;

        await editor.AskAsync("Draw again");
        await editor.DrawPictures(editor.Chat[^1]);

        var left = Pictures(editor, first);
        Assert.Equal(2, left.Length);
        Assert.DoesNotContain(left, p => p.Id == made);
        Assert.Contains(left, p => p.Semantics is null);
    }

    [Fact]
    public async Task A_new_picture_is_seen_over_one_that_fills_the_slide_and_under_the_rest()
    {
        var (editor, _) = await Proposed();
        editor.ShowSlide(first);
        editor.InsertImage(FakeImages.Png, "full.png");
        var full = editor.Selection.Single();
        editor.Execute("fill", new SetFrames([new FrameChange(full, new Rect(0, 0, 960, 540), 0)]));
        editor.InsertText();
        var words = editor.Selection.Single();

        await editor.DrawPictures(editor.Chat[^1]);

        var objects = editor.Session.Story.FindSlide(first)!.Objects;
        Assert.Equal(full, objects[0].Id);
        Assert.Equal(EditorController.GeneratedTag, objects[1].Semantics!.Tags.Single());
        Assert.Equal(words, objects[2].Id);
    }

    [Fact]
    public async Task Refusals_are_reported_and_what_failed_can_be_tried_again()
    {
        var (editor, _) = await Proposed();
        images.Answer = (n, _) => n == 1 ? throw new PictureException("The image service refused this description.") : Task.FromResult(new GeneratedPicture(FakeImages.Png, 0));

        await editor.DrawPictures(editor.Chat[^1]);

        var entry = editor.Chat[^1];
        Assert.Equal([first], entry.Pictures.Select(p => p.SlideId));
        Assert.Contains("1 of 2", entry.PictureReport);
        Assert.Contains("refused this description", entry.PictureReport);

        images.Answer = (_, _) => Task.FromResult(new GeneratedPicture([1, 2, 3], 0));
        await editor.DrawPictures(entry);
        Assert.Contains("not a picture", editor.Chat[^1].PictureReport);
        Assert.Single(editor.Chat[^1].Pictures);
    }

    [Fact]
    public async Task A_failure_that_would_repeat_stops_the_series()
    {
        var (editor, _) = await Proposed();
        images.Answer = (_, _) => throw new PictureException("The image service refused the key.", stopsSeries: true);

        await editor.DrawPictures(editor.Chat[^1]);

        Assert.Single(images.Requests);
        Assert.Equal(2, editor.Chat[^1].Pictures.Length);
    }

    [Fact]
    public async Task Stopping_keeps_what_was_drawn()
    {
        var (editor, _) = await Proposed();
        var waiting = new TaskCompletionSource<GeneratedPicture>();
        images.Answer = (n, token) => n == 1 ? Task.FromResult(new GeneratedPicture(FakeImages.Png, 0)) : waiting.Task.WaitAsync(token);

        var drawing = editor.DrawPictures(editor.Chat[^1]);
        Assert.True(editor.IsDrawing);
        Assert.Equal((2, 2), editor.DrawingProgress);
        Assert.Equal([PictureStatus.Done, PictureStatus.Drawing], editor.DrawingSeries.Select(p => p.Status));
        Assert.NotNull(editor.DrawingRemaining);
        editor.StopDrawing();
        await drawing;

        Assert.False(editor.IsDrawing);
        Assert.Single(Pictures(editor, first));
        Assert.Contains("Stopped", editor.Chat[^1].PictureReport);
        Assert.Equal([second], editor.Chat[^1].Pictures.Select(p => p.SlideId));
    }

    [Fact]
    public async Task Opening_another_document_ends_the_drawing_without_touching_it()
    {
        var (editor, _) = await Proposed();
        var waiting = new TaskCompletionSource<GeneratedPicture>();
        images.Answer = (_, token) => waiting.Task.WaitAsync(token);
        var drawing = editor.DrawPictures(editor.Chat[^1]);

        editor.NewDocument();
        await drawing;

        Assert.False(editor.IsDrawing);
        Assert.Equal(0, editor.Session.Version);
        Assert.Empty(editor.Chat);
    }

    [Fact]
    public async Task Proposals_for_missing_slides_or_without_words_are_refused()
    {
        var (editor, model) = await Proposed(() => [new { SlideId = "nothing", Prompt = "x" }]);

        Assert.Contains(model.Results, r => r.Contains("There is no slide"));
        Assert.Empty(editor.Chat[^1].Pictures);
    }

    [Fact]
    public async Task Without_an_image_model_the_assistant_has_no_such_tool()
    {
        images.Unavailable = "No image model.";
        var (editor, model) = await Proposed();

        Assert.DoesNotContain(model.Options!.Tools!, t => t.Name == "request_pictures");
        Assert.Empty(editor.Chat[^1].Pictures);
        Assert.Equal("No image model.", editor.PicturesUnavailable);
    }

    private static FoundryImages Configured(params (string Key, string Value)[] settings) => FoundryImages.Create(new ConfigurationBuilder()
        .AddInMemoryCollection(settings.Select(s => KeyValuePair.Create("AzureAIFoundry:" + s.Key, (string?)s.Value))).Build());

    [Fact]
    public async Task Image_settings_are_checked_without_showing_the_key()
    {
        var missing = Configured(("ApiKey", "secret-value"), ("Endpoint", "https://res.services.ai.azure.com"));
        var plain = Configured(("ApiKey", "secret-value"), ("Endpoint", "http://res.services.ai.azure.com"), ("ImageModelId", "m"));
        var good = Configured(("ApiKey", "secret-value"), ("Endpoint", "https://res.services.ai.azure.com/api/projects/p"), ("ImageModelId", "gpt-image"), ("ImageQuality", "low"));

        Assert.Contains("ImageModelId", missing.Unavailable);
        Assert.Contains("https", plain.Unavailable);
        Assert.DoesNotContain("secret-value", missing.Unavailable + plain.Unavailable);
        Assert.Null(good.Unavailable);
        Assert.Equal("gpt-image", good.Name);
        var refused = await Assert.ThrowsAsync<PictureException>(() => missing.GenerateAsync("x", PictureShape.Square, TestContext.Current.CancellationToken));
        Assert.True(refused.StopsSeries);
    }
}

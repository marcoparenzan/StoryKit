using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using StoryKit.AI.AgentFramework;

namespace StoryImages.Tests;

/// <summary>What is sent to the image service, checked against a server that is not there.</summary>
public class ServiceTests
{
    private sealed class Service(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(string Address, string ContentType, string Body)> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            Received.Add((request.RequestUri!.ToString(), request.Content.Headers.ContentType!.ToString(), Encoding.Latin1.GetString(body)));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"data":[{"b64_json":"AQID"}]}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private static FoundryImageMaker Maker(Service service) => FoundryImageMaker.Create(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureAIFoundry:Endpoint"] = "https://example.invalid",
            ["AzureAIFoundry:ApiKey"] = "not-a-key",
            ["AzureAIFoundry:ImageModelId"] = "image-model",
            ["AzureAIFoundry:ImageQuality"] = "low",
        }).Build(),
        new HttpClientPipelineTransport(new HttpClient(service)));

    [Fact]
    public async Task Reference_pictures_are_sent_to_the_editing_address_one_part_each()
    {
        var service = new Service();

        var bytes = await Maker(service).MakeAsync("A wave", ImageShape.Portrait,
            [new ReferenceImage("secret-name.png", "image/png", new byte[] { 9 }), new ReferenceImage("b.jpg", "image/jpeg", new byte[] { 8 })],
            TestContext.Current.CancellationToken);

        Assert.Equal([1, 2, 3], bytes);
        var (address, type, body) = Assert.Single(service.Received);
        Assert.Equal("https://example.invalid/openai/v1/images/edits", address);
        Assert.StartsWith("multipart/form-data; boundary=", type);
        Assert.Contains("name=\"model\"\r\n\r\nimage-model", body);
        Assert.Contains("name=\"prompt\"\r\n\r\nA wave", body);
        Assert.Contains("name=\"size\"\r\n\r\n1024x1536", body);
        Assert.Contains("name=\"quality\"\r\n\r\nlow", body);
        Assert.Equal(2, body.Split("name=\"image[]\"").Length - 1);
        Assert.Contains("filename=\"reference-2.jpeg\"", body);
        Assert.DoesNotContain("secret-name", body);
    }

    [Fact]
    public async Task Without_references_the_picture_is_asked_from_the_description()
    {
        var service = new Service();

        await Maker(service).MakeAsync("A wave", ImageShape.Square, [], TestContext.Current.CancellationToken);

        var (address, type, body) = Assert.Single(service.Received);
        Assert.EndsWith("/images/generations", address);
        Assert.StartsWith("application/json", type);
        Assert.Contains("\"size\":\"1024x1024\"", body);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "refused the key", true)]
    [InlineData(HttpStatusCode.NotFound, "does not take reference pictures", true)]
    [InlineData(HttpStatusCode.BadRequest, "may not allow the subject", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "busy", true)]
    public async Task A_refusal_is_said_in_words_without_the_key_and_not_repeated(HttpStatusCode status, string message, bool stops)
    {
        var service = new Service(status);

        var problem = await Assert.ThrowsAsync<ImageException>(() => Maker(service).MakeAsync("x", ImageShape.Square,
            [new ReferenceImage("a.png", "image/png", new byte[] { 1 })], TestContext.Current.CancellationToken));

        Assert.Contains(message, problem.Message);
        Assert.Equal(stops, problem.StopsSeries);
        Assert.DoesNotContain("not-a-key", problem.Message);
        Assert.Single(service.Received);
    }

    [Fact]
    public void Missing_settings_are_named()
    {
        var maker = FoundryImageMaker.Create(new ConfigurationBuilder().Build());

        Assert.Contains("AzureAIFoundry:ImageModelId", maker.Unavailable);
    }
}

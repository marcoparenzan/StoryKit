using System.ClientModel;
using Microsoft.Extensions.Configuration;
using OpenAI;
using OpenAI.Images;

namespace StoryPoint.AI.AgentFramework;

/// <summary>
/// Pictures from an image model deployed on Azure AI Foundry. The description of the picture is sent to the service;
/// the key stays in this process and never appears in messages.
/// </summary>
public sealed class FoundryImages : IPictureGenerator
{
    private readonly ImageClient? client;
    private readonly GeneratedImageQuality? quality;

    private FoundryImages(string? unavailable, string name, ImageClient? client, GeneratedImageQuality? quality)
    {
        (Unavailable, Name, this.client, this.quality) = (unavailable, name, client, quality);
    }

    public string? Unavailable { get; }
    public string Name { get; }

    /// <summary>
    /// Reads <c>AzureAIFoundry:Endpoint</c>, <c>:ApiKey</c>, <c>:ImageModelId</c> and optionally <c>:ImageQuality</c>
    /// (low, medium or high). Missing or wrong settings give a generator that says what is wrong.
    /// </summary>
    public static FoundryImages Create(IConfiguration configuration)
    {
        var settings = configuration.GetSection(FoundryAssistant.Section);
        var (endpoint, key, model) = (settings["Endpoint"]?.Trim(), settings["ApiKey"]?.Trim(), settings["ImageModelId"]?.Trim());
        FoundryImages Not(string reason) => new(reason, model ?? "", null, null);

        var missing = new[] { ("Endpoint", endpoint), ("ApiKey", key), ("ImageModelId", model) }
            .Where(s => string.IsNullOrEmpty(s.Item2)).Select(s => $"{FoundryAssistant.Section}:{s.Item1}").ToList();
        if (missing.Count > 0) return Not($"Pictures cannot be generated. Missing: {string.Join(", ", missing)}. See USAGE.md.");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return Not($"{FoundryAssistant.Section}:Endpoint must be an https address.");
#pragma warning disable OPENAI001
        GeneratedImageQuality? chosen = settings["ImageQuality"]?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "low" => GeneratedImageQuality.LowQuality,
            "medium" => GeneratedImageQuality.MediumQuality,
            "high" => GeneratedImageQuality.HighQuality,
            _ => (GeneratedImageQuality?)GeneratedImageQuality.Auto,
        };
#pragma warning restore OPENAI001
        var service = new OpenAIClient(new ApiKeyCredential(key!),
            new OpenAIClientOptions { Endpoint = FoundryAssistant.OpenAiEndpoint(uri), NetworkTimeout = TimeSpan.FromMinutes(5) });
        return new FoundryImages(null, model!, service.GetImageClient(model), chosen);
    }

    public async Task<GeneratedPicture> GenerateAsync(string prompt, PictureShape shape, CancellationToken cancellationToken)
    {
        if (client is null) throw new PictureException(Unavailable!, stopsSeries: true);
#pragma warning disable OPENAI001 // the sizes of the current image models
        var options = new ImageGenerationOptions
        {
            Size = shape switch
            {
                PictureShape.Landscape => GeneratedImageSize.W1536xH1024,
                PictureShape.Portrait => GeneratedImageSize.W1024xH1536,
                _ => GeneratedImageSize.W1024xH1024,
            },
            Quality = quality,
        };
#pragma warning restore OPENAI001
        try
        {
            GeneratedImage image = await client.GenerateImageAsync(prompt, options, cancellationToken);
            if (image.ImageBytes is not { } bytes) throw new PictureException("The service answered without a picture.");
            return new GeneratedPicture(bytes.ToArray(), 0);
        }
        catch (ClientResultException e)
        {
            throw new PictureException(e.Status switch
            {
                401 or 403 => "The image service refused the key.",
                404 => $"The image service does not know the model '{Name}'.",
                429 => "The image service is busy or its limit is reached. Try again later.",
                400 => "The image service refused this description (it may not allow the subject).",
                0 => "The image service could not be reached.",
                _ => $"The image service reported an error ({e.Status}).",
            }, stopsSeries: e.Status is 0 or 401 or 403 or 404 or 429, inner: e);
        }
        catch (HttpRequestException e)
        {
            throw new PictureException("The image service could not be reached.", stopsSeries: true, inner: e);
        }
    }
}

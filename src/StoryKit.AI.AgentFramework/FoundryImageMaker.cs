using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OpenAI;
using OpenAI.Images;

namespace StoryKit.AI.AgentFramework;

/// <summary>
/// Pictures from an image model deployed on Azure AI Foundry. Without references the model draws from the description;
/// with them it is asked to edit, which takes several pictures. The description and the pictures are sent to the
/// service; the key stays in this process and never appears in messages.
/// </summary>
public sealed class FoundryImageMaker : IImageMaker
{
    public const int MaxReferences = 10;
    private readonly ImageClient? client;
    private readonly string? quality;

    private FoundryImageMaker(string? unavailable, string name, ImageClient? client, string? quality)
    {
        (Unavailable, Name, this.client, this.quality) = (unavailable, name, client, quality);
    }

    public string? Unavailable { get; }
    public string Name { get; }

    /// <summary>
    /// Reads <c>AzureAIFoundry:Endpoint</c>, <c>:ApiKey</c>, <c>:ImageModelId</c> and optionally <c>:ImageQuality</c>
    /// (low, medium or high).
    /// </summary>
    /// <param name="transport">How requests travel; null for the network.</param>
    public static FoundryImageMaker Create(IConfiguration configuration, PipelineTransport? transport = null)
    {
        var settings = configuration.GetSection(FoundryAssistant.Section);
        var (endpoint, key, model) = (settings["Endpoint"]?.Trim(), settings["ApiKey"]?.Trim(), settings["ImageModelId"]?.Trim());
        FoundryImageMaker Not(string reason) => new(reason, model ?? "", null, null);

        var missing = new[] { ("Endpoint", endpoint), ("ApiKey", key), ("ImageModelId", model) }
            .Where(s => string.IsNullOrEmpty(s.Item2)).Select(s => $"{FoundryAssistant.Section}:{s.Item1}").ToList();
        if (missing.Count > 0) return Not($"Pictures cannot be generated. Missing: {string.Join(", ", missing)}. See USAGE.md.");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return Not($"{FoundryAssistant.Section}:Endpoint must be an https address.");
        var chosen = settings["ImageQuality"]?.Trim().ToLowerInvariant() is { Length: > 0 } asked
            ? asked is "low" or "medium" or "high" ? asked : "auto"
            : null;
        var options = new OpenAIClientOptions
        {
            Endpoint = FoundryAssistant.OpenAiEndpoint(uri), NetworkTimeout = TimeSpan.FromMinutes(5),
            // A picture costs money: a request is not repeated on its own.
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        if (transport is not null) options.Transport = transport;
        return new FoundryImageMaker(null, model!, new OpenAIClient(new ApiKeyCredential(key!), options).GetImageClient(model), chosen);
    }

    public async Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken)
    {
        if (client is null) throw new ImageException(Unavailable!, stopsSeries: true);
        if (references.Count > MaxReferences) throw new ImageException($"At most {MaxReferences} reference pictures can be sent.");
        var size = shape switch { ImageShape.Landscape => "1536x1024", ImageShape.Portrait => "1024x1536", _ => "1024x1024" };
        try
        {
            var request = new RequestOptions { CancellationToken = cancellationToken };
            ClientResult result;
            if (references.Count == 0)
            {
#pragma warning disable OPENAI001 // the sizes and qualities of the current image models
                var options = new ImageGenerationOptions
                {
                    Size = shape switch
                    {
                        ImageShape.Landscape => GeneratedImageSize.W1536xH1024,
                        ImageShape.Portrait => GeneratedImageSize.W1024xH1536,
                        _ => GeneratedImageSize.W1024xH1024,
                    },
                    Quality = quality switch
                    {
                        "low" => GeneratedImageQuality.LowQuality,
                        "medium" => GeneratedImageQuality.MediumQuality,
                        "high" => GeneratedImageQuality.HighQuality,
                        "auto" => GeneratedImageQuality.Auto,
                        _ => (GeneratedImageQuality?)null,
                    },
                };
#pragma warning restore OPENAI001
                GeneratedImage image = await client.GenerateImageAsync(prompt, options, cancellationToken);
                return image.ImageBytes?.ToArray() ?? throw new ImageException("The service answered without a picture.");
            }
            else
            {
                using var form = new MultipartFormDataContent();
                Field("model", Name);
                Field("prompt", prompt);
                Field("size", size);
                if (quality is not null) Field("quality", quality);
                for (var i = 0; i < references.Count; i++)
                {
                    var reference = references[i];
                    var part = new ReadOnlyMemoryContent(reference.Bytes);
                    part.Headers.ContentType = new MediaTypeHeaderValue(reference.MediaType);
                    // Quoted names, and a file name of plain characters: the names of files stay here.
                    var extension = reference.MediaType[(reference.MediaType.IndexOf('/') + 1)..];
                    part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
                    {
                        Name = "\"image[]\"", FileName = $"\"reference-{i + 1}.{extension}\"",
                    };
                    form.Add(part);
                }
                using var content = BinaryContent.Create(BinaryData.FromBytes(await form.ReadAsByteArrayAsync(cancellationToken)));
                result = await client.GenerateImageEditsAsync(content, form.Headers.ContentType!.ToString(), request);

                void Field(string name, string value)
                {
                    var part = new StringContent(value);
                    part.Headers.ContentType = null;
                    part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
                    form.Add(part);
                }
            }
            return Picture(result.GetRawResponse().Content);
        }
        catch (ClientResultException e)
        {
            throw new ImageException(e.Status switch
            {
                401 or 403 => "The image service refused the key.",
                404 => $"The image service does not know the model '{Name}'" + (references.Count > 0 ? " or does not take reference pictures." : "."),
                429 => "The image service is busy or its limit is reached. Try again later.",
                400 => references.Count > 0
                    ? "The image service refused the request: it may not allow the subject, or not take these reference pictures."
                    : "The image service refused this description (it may not allow the subject).",
                0 => "The image service could not be reached.",
                _ => $"The image service reported an error ({e.Status}).",
            }, stopsSeries: e.Status is 0 or 401 or 403 or 404 or 429, inner: e);
        }
        catch (HttpRequestException e)
        {
            throw new ImageException("The image service could not be reached.", stopsSeries: true, inner: e);
        }
    }

    private static byte[] Picture(BinaryData answer)
    {
        try
        {
            using var json = JsonDocument.Parse(answer.ToMemory());
            if (json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
                && data[0].TryGetProperty("b64_json", out var encoded) && encoded.GetString() is { Length: > 0 } text)
                return Convert.FromBase64String(text);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            throw new ImageException("The service answered in a way that could not be read.", inner: e);
        }
        throw new ImageException("The service answered without a picture.");
    }
}

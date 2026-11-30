namespace StoryKit.AI;

/// <summary>The shapes image models draw; other sizes are obtained from the nearest one.</summary>
public enum ImageShape { Square, Landscape, Portrait }

/// <summary>A picture sent along, so that what is drawn takes after it.</summary>
public sealed record ReferenceImage(string Name, string MediaType, ReadOnlyMemory<byte> Bytes);

/// <summary>A request the service refused or could not answer; the message says why, without any secret.</summary>
public sealed class ImageException(string message, bool stopsSeries = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The next requests would fail the same way (wrong key, unknown model, no connection).</summary>
    public bool StopsSeries => stopsSeries;
}

/// <summary>Draws pictures from a description, possibly after reference pictures. Implemented by an adapter.</summary>
public interface IImageMaker
{
    /// <summary>Why pictures cannot be drawn; null when they can.</summary>
    string? Unavailable { get; }

    /// <summary>The name of the model.</summary>
    string Name { get; }

    /// <returns>The bytes of the picture.</returns>
    /// <exception cref="ImageException">The service did not give a picture.</exception>
    Task<byte[]> MakeAsync(string prompt, ImageShape shape, IReadOnlyList<ReferenceImage> references, CancellationToken cancellationToken);
}

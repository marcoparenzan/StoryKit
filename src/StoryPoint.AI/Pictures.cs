namespace StoryPoint.AI;

public enum PictureShape { Landscape, Portrait, Square }

/// <summary>A picture the assistant proposes to draw for a slide. Nothing is drawn until the person asks.</summary>
public sealed record PictureRequest(string SlideId, string Prompt);

/// <param name="Tokens">What the service counted, when it says so.</param>
public sealed record GeneratedPicture(byte[] Bytes, long Tokens);

/// <summary>A request the service refused or could not answer; the message says why, without any secret.</summary>
public sealed class PictureException(string message, bool stopsSeries = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The next requests would fail the same way (wrong key, unknown model, no connection).</summary>
    public bool StopsSeries => stopsSeries;
}

/// <summary>Draws pictures from a description. Implemented by an adapter chosen by the host.</summary>
public interface IPictureGenerator
{
    /// <summary>Why pictures cannot be drawn; null when they can.</summary>
    string? Unavailable { get; }

    /// <summary>The name of the model.</summary>
    string Name { get; }

    /// <exception cref="PictureException">The service did not give a picture.</exception>
    Task<GeneratedPicture> GenerateAsync(string prompt, PictureShape shape, CancellationToken cancellationToken);
}

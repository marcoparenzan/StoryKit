namespace StoryPoint.Speech;

/// <summary>The audio a recognizer takes: PCM, 16 kHz, 16 bit little-endian, one channel.</summary>
public static class SpeechAudio
{
    public const int SampleRate = 16000;
    public const int BytesPerSecond = SampleRate * 2;
    /// <summary>The most one piece of audio may hold (two seconds).</summary>
    public const int MaxChunkBytes = 2 * BytesPerSecond;
}

public enum SpeechResultKind
{
    /// <summary>What has been understood so far of the sentence being said; the next one replaces it.</summary>
    Partial,
    /// <summary>A finished sentence.</summary>
    Final,
    /// <summary>Why recognition stopped; no more results follow.</summary>
    Error,
}

public sealed record SpeechResult(SpeechResultKind Kind, string Text);

/// <summary>Turns speech into text. Implemented by an adapter chosen by the host.</summary>
public interface ISpeechRecognizer
{
    /// <summary>Why speech cannot be recognized; null when it can.</summary>
    string? Unavailable { get; }

    /// <summary>The language that is listened for, such as it-IT.</summary>
    string Language { get; }

    /// <param name="results">Receives what is understood. It may be called from any thread.</param>
    Task<ISpeechSession> StartAsync(Action<SpeechResult> results, CancellationToken cancellationToken);
}

/// <summary>One stretch of listening. Disposing it without stopping abandons what is still being recognized.</summary>
public interface ISpeechSession : IAsyncDisposable
{
    /// <summary>The next piece of audio, in the format of <see cref="SpeechAudio"/>.</summary>
    void Write(ReadOnlySpan<byte> audio);

    /// <summary>Ends the audio and waits for the last results.</summary>
    Task StopAsync(CancellationToken cancellationToken);
}

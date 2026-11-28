using StoryPoint.Speech;

namespace StoryPoint.UI;

/// <summary>
/// Speaking instead of typing. What is understood goes into the draft of the chat message, which the person can
/// correct; nothing is sent until they send it.
/// </summary>
public sealed partial class EditorController
{
    /// <summary>A forgotten microphone stops by itself after this much audio.</summary>
    public static readonly TimeSpan ListeningLimit = TimeSpan.FromMinutes(5);

    private readonly Lock speechGate = new();
    private ISpeechSession? listening;
    private int speechRound;
    private long heardBytes;

    public string? SpeechUnavailable => speech is null ? "Speech input is not configured." : speech.Unavailable;
    public string SpeechLanguage => speech?.Language ?? "";
    /// <summary>The microphone is wanted: audio is being recognized.</summary>
    public bool IsListening => listening is not null;
    /// <summary>Between starting and listening, or while the last results are awaited.</summary>
    public bool SpeechBusy { get; private set; }
    /// <summary>The sentence being said, as understood so far.</summary>
    public string SpeechPartial { get; private set; } = "";
    public string? SpeechError { get; private set; }

    /// <summary>The message being written to the assistant, by hand or by voice.</summary>
    public string ChatDraft { get; set; } = "";

    /// <summary>Raised with a failure of the speech service, for the log of the host.</summary>
    public event Action<Exception>? SpeechFailed;

    /// <summary>Starts recognizing. The caller then sends the audio with <see cref="HearAudio"/>.</summary>
    public async Task<bool> StartListening()
    {
        if (SpeechUnavailable is not null || IsListening || SpeechBusy) return false;
        var round = ++speechRound;
        (SpeechBusy, SpeechError, SpeechPartial, heardBytes) = (true, null, "", 0);
        Notify();
        try
        {
            var session = await speech!.StartAsync(result => Heard(round, result), CancellationToken.None);
            // The window or the document went away meanwhile, or the service refused at once.
            if (round != speechRound || SpeechError is not null)
            {
                await session.DisposeAsync();
                return false;
            }
            listening = session;
            return true;
        }
        // The adapter and its native library fail in ways of their own; none may end the editor.
        catch (Exception e)
        {
            SpeechFailed?.Invoke(e);
            if (round == speechRound) SpeechError = "Listening could not start.";
            return false;
        }
        finally
        {
            SpeechBusy = false;
            Notify();
        }
    }

    /// <summary>A piece of audio from the microphone. Pieces that make no sense are ignored.</summary>
    public void HearAudio(byte[] audio)
    {
        if (listening is not { } session || audio.Length is 0 or > SpeechAudio.MaxChunkBytes || audio.Length % 2 != 0) return;
        session.Write(audio);
        heardBytes += audio.Length;
        if (heardBytes < ListeningLimit.TotalSeconds * SpeechAudio.BytesPerSecond) return;
        SpeechError = $"Listening stopped after {ListeningLimit.TotalMinutes:0} minutes.";
        _ = StopListening();
    }

    private void Heard(int round, SpeechResult result)
    {
        lock (speechGate)
        {
            if (round != speechRound) return;
            switch (result.Kind)
            {
                case SpeechResultKind.Partial:
                    SpeechPartial = result.Text;
                    break;
                case SpeechResultKind.Final:
                    var separator = ChatDraft.Length == 0 || char.IsWhiteSpace(ChatDraft[^1]) ? "" : " ";
                    var text = ChatDraft + separator + result.Text;
                    ChatDraft = text.Length > MessageLimit ? text[..MessageLimit] : text;
                    SpeechPartial = "";
                    break;
                case SpeechResultKind.Error:
                    (SpeechError, SpeechPartial) = (result.Text, "");
                    // Ending a session from inside its own callback is not safe.
                    _ = Task.Run(StopListening);
                    break;
            }
        }
        Notify();
    }

    /// <summary>Ends the audio, waits for the last words and stops.</summary>
    public async Task StopListening()
    {
        if (Interlocked.Exchange(ref listening, null) is not { } session) return;
        SpeechBusy = true;
        Notify();
        try
        {
            await session.StopAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            SpeechFailed?.Invoke(e);
            SpeechError ??= "The last words could not be recognized.";
        }
        finally
        {
            await session.DisposeAsync();
            (SpeechBusy, SpeechPartial) = (false, "");
            Notify();
        }
    }

    /// <summary>The browser could not give the microphone.</summary>
    public async Task MicrophoneRefused()
    {
        await StopListening();
        SpeechError = "The microphone could not be used. Allow it for this page and check that one is connected.";
        Notify();
    }

    /// <summary>Stops without waiting: what is still being recognized is discarded.</summary>
    private void AbandonListening()
    {
        lock (speechGate) speechRound++;
        (SpeechPartial, SpeechError) = ("", null);
        if (Interlocked.Exchange(ref listening, null) is { } session) _ = session.DisposeAsync().AsTask();
    }
}

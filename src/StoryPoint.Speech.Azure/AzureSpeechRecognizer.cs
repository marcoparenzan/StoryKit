using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Configuration;

namespace StoryPoint.Speech.Azure;

/// <summary>
/// Speech recognition with Azure AI Speech. The audio of the user is sent to the service; the key stays in this
/// process and never appears in messages.
/// </summary>
public sealed class AzureSpeechRecognizer : ISpeechRecognizer
{
    public const string Section = "AzureSpeech";
    private const string DefaultLanguage = "en-US";

    private readonly Func<SpeechConfig>? configure;

    private AzureSpeechRecognizer(string? unavailable, string language, Func<SpeechConfig>? configure)
    {
        (Unavailable, Language, this.configure) = (unavailable, language, configure);
    }

    public string? Unavailable { get; }
    public string Language { get; }

    /// <summary>
    /// Reads <c>AzureSpeech:ApiKey</c>, <c>:Region</c> (or <c>:Endpoint</c>) and <c>:RecognitionLanguage</c>. Missing
    /// or wrong settings give a recognizer that says what is wrong.
    /// </summary>
    public static AzureSpeechRecognizer Create(IConfiguration configuration)
    {
        var settings = configuration.GetSection(Section);
        var (key, region, endpoint) = (settings["ApiKey"]?.Trim(), settings["Region"]?.Trim(), settings["Endpoint"]?.Trim());
        var language = settings["RecognitionLanguage"] is { Length: > 0 } chosen ? chosen.Trim() : DefaultLanguage;
        AzureSpeechRecognizer Not(string reason) => new(reason, language, null);

        if (string.IsNullOrEmpty(key) || (string.IsNullOrEmpty(region) && string.IsNullOrEmpty(endpoint)))
            return Not($"Speech input is not configured: set {Section}:ApiKey and {Section}:Region. See USAGE.md.");
        if (language.Length > 20 || !language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return Not($"{Section}:RecognitionLanguage is not a language such as it-IT.");
        if (!string.IsNullOrEmpty(endpoint))
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var address) || address.Scheme is not ("https" or "wss"))
                return Not($"{Section}:Endpoint must be an https or wss address.");
            return new AzureSpeechRecognizer(null, language, () => SpeechConfig.FromEndpoint(address, key));
        }
        if (!region!.All(char.IsAsciiLetterOrDigit)) return Not($"{Section}:Region is not a region name such as italynorth.");
        return new AzureSpeechRecognizer(null, language, () => SpeechConfig.FromSubscription(key, region));
    }

    public async Task<ISpeechSession> StartAsync(Action<SpeechResult> results, CancellationToken cancellationToken)
    {
        if (configure is null) throw new InvalidOperationException(Unavailable);
        var config = configure();
        config.SpeechRecognitionLanguage = Language;
        var session = new Session(config, results);
        try
        {
            await session.Recognizer.StartContinuousRecognitionAsync().WaitAsync(cancellationToken);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private sealed class Session : ISpeechSession
    {
        private static readonly TimeSpan LastResults = TimeSpan.FromSeconds(10);
        private readonly PushAudioInputStream stream;
        private readonly AudioConfig audio;
        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool closed;

        public SpeechRecognizer Recognizer { get; }

        public Session(SpeechConfig config, Action<SpeechResult> results)
        {
            stream = AudioInputStream.CreatePushStream(AudioStreamFormat.GetWaveFormatPCM(SpeechAudio.SampleRate, 16, 1));
            audio = AudioConfig.FromStreamInput(stream);
            Recognizer = new SpeechRecognizer(config, audio);
            Recognizer.Recognizing += (_, e) => results(new SpeechResult(SpeechResultKind.Partial, e.Result.Text));
            Recognizer.Recognized += (_, e) =>
            {
                if (e.Result.Reason == ResultReason.RecognizedSpeech && e.Result.Text.Length > 0)
                    results(new SpeechResult(SpeechResultKind.Final, e.Result.Text));
            };
            Recognizer.Canceled += (_, e) =>
            {
                // The details may name addresses and requests: only the kind of error is shown.
                if (e.Reason == CancellationReason.Error) results(new SpeechResult(SpeechResultKind.Error, Describe(e.ErrorCode)));
                ended.TrySetResult();
            };
            Recognizer.SessionStopped += (_, _) => ended.TrySetResult();
        }

        private static string Describe(CancellationErrorCode code) => code switch
        {
            CancellationErrorCode.AuthenticationFailure or CancellationErrorCode.Forbidden => "The speech service refused the key or region.",
            CancellationErrorCode.ConnectionFailure or CancellationErrorCode.ServiceTimeout => "The speech service could not be reached.",
            CancellationErrorCode.TooManyRequests => "The speech service is busy or its limit is reached.",
            _ => $"The speech service reported an error ({code}).",
        };

        public void Write(ReadOnlySpan<byte> bytes)
        {
            lock (ended)
                if (!closed) stream.Write(bytes.ToArray());
        }

        private void CloseAudio()
        {
            lock (ended)
            {
                if (closed) return;
                closed = true;
                stream.Close();
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            CloseAudio();
            // The service answers for what it has received before the session ends.
            await Task.WhenAny(ended.Task, Task.Delay(LastResults, cancellationToken));
            await Recognizer.StopContinuousRecognitionAsync().WaitAsync(LastResults, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            CloseAudio();
            if (!ended.Task.IsCompleted)
            {
                try { await Recognizer.StopContinuousRecognitionAsync().WaitAsync(LastResults); }
                catch (Exception e) when (e is TimeoutException or ApplicationException or InvalidOperationException) { /* Abandoned anyway. */ }
            }
            Recognizer.Dispose();
            audio.Dispose();
            stream.Dispose();
        }
    }
}

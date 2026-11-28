using Microsoft.Extensions.Configuration;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Speech;
using StoryPoint.Speech.Azure;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>A recognizer whose results the test decides.</summary>
internal sealed class FakeRecognizer : ISpeechRecognizer
{
    public sealed class Session : ISpeechSession
    {
        public Action<SpeechResult> Results { get; init; } = _ => { };
        public List<byte> Audio { get; } = [];
        public bool Stopped { get; private set; }
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>What is recognized only once the audio has ended.</summary>
        public string? LastWords { get; set; }

        public void Write(ReadOnlySpan<byte> audio) => Audio.AddRange(audio);

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Stopped = true;
            if (LastWords is not null) Results(new SpeechResult(SpeechResultKind.Final, LastWords));
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    public List<Session> Sessions { get; } = [];
    public Task Gate { get; set; } = Task.CompletedTask;
    public Exception? Failure { get; set; }
    public string? Unavailable { get; set; }
    public string Language => "it-IT";

    public async Task<ISpeechSession> StartAsync(Action<SpeechResult> results, CancellationToken cancellationToken)
    {
        await Gate;
        if (Failure is not null) throw Failure;
        var session = new Session { Results = results };
        Sessions.Add(session);
        return session;
    }
}

public class SpeechTests
{
    private readonly FakeRecognizer speech = new();

    private EditorController Editor(AssistantTurn? assistant = null) =>
        new(new Workspace(TestData.NewTemporaryFolder()), assistant: assistant, speech: speech);

    private static SpeechResult Part(string text) => new(SpeechResultKind.Partial, text);
    private static SpeechResult Done(string text) => new(SpeechResultKind.Final, text);

    [Fact]
    public async Task What_is_said_becomes_an_editable_draft_that_is_not_sent()
    {
        var editor = Editor();
        editor.ChatDraft = "Per favore";

        Assert.True(await editor.StartListening());
        var session = speech.Sessions.Single();
        editor.HearAudio([1, 2, 3, 4]);
        session.Results(Part("crea una"));
        Assert.Equal(("crea una", "Per favore"), (editor.SpeechPartial, editor.ChatDraft));
        session.Results(Done("crea una slide."));
        Assert.Equal(("", "Per favore crea una slide."), (editor.SpeechPartial, editor.ChatDraft));
        editor.ChatDraft += " Corretta a mano. ";
        session.LastWords = "Grazie.";
        await editor.StopListening();

        Assert.False(editor.IsListening);
        Assert.True(session.Stopped);
        Assert.Equal([1, 2, 3, 4], session.Audio);
        Assert.Equal("Per favore crea una slide. Corretta a mano. Grazie.", editor.ChatDraft);
        Assert.Empty(editor.Chat);
        await session.Disposed.Task;
    }

    [Fact]
    public async Task Audio_is_accepted_only_while_listening_and_in_sensible_pieces()
    {
        var editor = Editor();
        editor.HearAudio([1, 2]);

        await editor.StartListening();
        var session = speech.Sessions.Single();
        editor.HearAudio([]);
        editor.HearAudio([1]);
        editor.HearAudio(new byte[SpeechAudio.MaxChunkBytes + 2]);
        editor.HearAudio([5, 6]);
        await editor.StopListening();
        editor.HearAudio([7, 8]);

        Assert.Equal([5, 6], session.Audio);
    }

    [Fact]
    public async Task A_forgotten_microphone_stops_by_itself()
    {
        var editor = Editor();
        await editor.StartListening();
        var piece = new byte[SpeechAudio.MaxChunkBytes];
        var pieces = (int)(EditorController.ListeningLimit.TotalSeconds * SpeechAudio.BytesPerSecond / piece.Length);

        for (var i = 0; i < pieces; i++) editor.HearAudio(piece);

        await speech.Sessions.Single().Disposed.Task;
        Assert.False(editor.IsListening);
        Assert.Contains("5 minutes", editor.SpeechError);
    }

    [Fact]
    public async Task An_error_of_the_service_ends_listening_and_keeps_the_words()
    {
        var editor = Editor();
        await editor.StartListening();
        var session = speech.Sessions.Single();
        session.Results(Done("prima frase"));

        session.Results(new SpeechResult(SpeechResultKind.Error, "The speech service could not be reached."));

        await session.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(editor.IsListening);
        Assert.Equal("The speech service could not be reached.", editor.SpeechError);
        Assert.Equal("prima frase", editor.ChatDraft);
        await editor.StartListening();
        Assert.Null(editor.SpeechError);
    }

    [Fact]
    public async Task Opening_another_document_discards_what_is_being_heard()
    {
        var editor = Editor();
        await editor.StartListening();
        var session = speech.Sessions.Single();
        session.Results(Done("vecchio"));

        editor.NewDocument();
        session.Results(Done("tardi"));

        Assert.False(editor.IsListening);
        Assert.Equal("", editor.ChatDraft);
        await session.Disposed.Task;
        Assert.False(session.Stopped);
    }

    [Fact]
    public async Task A_window_closed_while_starting_leaves_nothing_listening()
    {
        var editor = Editor();
        var gate = new TaskCompletionSource();
        speech.Gate = gate.Task;
        var starting = editor.StartListening();
        Assert.True(editor.SpeechBusy);
        Assert.False(await editor.StartListening());

        editor.Dispose();
        gate.SetResult();

        Assert.False(await starting);
        Assert.False(editor.IsListening);
        await speech.Sessions.Single().Disposed.Task;
    }

    [Fact]
    public async Task Problems_are_explained_without_stopping_the_editor()
    {
        var editor = Editor();
        speech.Failure = new DllNotFoundException("native library");
        Exception? logged = null;
        editor.SpeechFailed += e => logged = e;

        Assert.False(await editor.StartListening());
        Assert.Equal("Listening could not start.", editor.SpeechError);
        Assert.Same(speech.Failure, logged);

        speech.Failure = null;
        await editor.StartListening();
        await editor.MicrophoneRefused();
        Assert.False(editor.IsListening);
        Assert.Contains("microphone", editor.SpeechError);

        speech.Unavailable = "No key.";
        Assert.False(await editor.StartListening());
        Assert.Equal("No key.", editor.SpeechUnavailable);
        Assert.NotNull(new EditorController(new Workspace(TestData.NewTemporaryFolder())).SpeechUnavailable);
    }

    private static AzureSpeechRecognizer Configured(params (string Key, string Value)[] settings) =>
        AzureSpeechRecognizer.Create(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => KeyValuePair.Create("AzureSpeech:" + s.Key, (string?)s.Value))).Build());

    [Theory]
    [InlineData("", "italynorth", "", "ApiKey")]
    [InlineData("secret-value", "", "", "Region")]
    [InlineData("secret-value", "italy north/../x", "", "region name")]
    [InlineData("secret-value", "", "http://example.test", "https")]
    public void Wrong_settings_are_named_without_showing_the_key(string key, string region, string endpoint, string expected)
    {
        var recognizer = Configured(("ApiKey", key), ("Region", region), ("Endpoint", endpoint));

        Assert.Contains(expected, recognizer.Unavailable);
        Assert.DoesNotContain("secret-value", recognizer.Unavailable);
    }

    [Fact]
    public async Task Complete_settings_are_accepted()
    {
        var recognizer = Configured(("ApiKey", "secret-value"), ("Region", "italynorth"), ("RecognitionLanguage", "it-IT"));

        Assert.Null(recognizer.Unavailable);
        Assert.Equal("it-IT", recognizer.Language);
        Assert.Equal("en-US", Configured(("ApiKey", "k"), ("Region", "westeurope")).Language);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Configured().StartAsync(_ => { }, TestContext.Current.CancellationToken));
    }
}

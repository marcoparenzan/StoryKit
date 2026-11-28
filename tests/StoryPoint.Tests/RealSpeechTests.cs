using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;
using StoryPoint.Speech;
using StoryPoint.Speech.Azure;

namespace StoryPoint.Tests;

/// <summary>
/// One request to the real speech service. Skipped unless <c>STORYPOINT_SPEECH_CONFIG</c> names a JSON file with an
/// <c>AzureSpeech</c> section; it costs a few seconds of recognition. The spoken audio is made by the voices of
/// Windows, so no recording is needed.
/// </summary>
public class RealSpeechTests
{
    private const string Variable = "STORYPOINT_SPEECH_CONFIG";

    [Fact]
    public async Task A_sentence_is_recognized_in_parts_and_in_full()
    {
        var file = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipWhen(string.IsNullOrEmpty(file), $"Set {Variable} to run it.");
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("The test audio is made by Windows.");
            return;
        }
        var recognizer = AzureSpeechRecognizer.Create(new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file!)).Build());
        Assert.Null(recognizer.Unavailable);
        var wave = Path.Combine(TestData.NewTemporaryFolder(), "spoken.wav");
        var (sentence, expected) = recognizer.Language.StartsWith("it", StringComparison.OrdinalIgnoreCase)
            ? ("Crea una nuova diapositiva quadrata con un titolo.", "quadrat")
            : ("Create a new square slide with a title.", "square");
        Assert.SkipUnless(Speak(sentence, recognizer.Language, wave), $"Windows has no voice for {recognizer.Language}.");

        var results = new List<SpeechResult>();
        await using (var session = await recognizer.StartAsync(r => { lock (results) results.Add(r); }, TestContext.Current.CancellationToken))
        {
            // The header of the file is skipped; the rest arrives in tenths of a second, as from a microphone.
            var audio = (await File.ReadAllBytesAsync(wave, TestContext.Current.CancellationToken)).AsMemory(44);
            for (var at = 0; at < audio.Length; at += SpeechAudio.BytesPerSecond / 10)
            {
                session.Write(audio.Span[at..Math.Min(at + SpeechAudio.BytesPerSecond / 10, audio.Length)]);
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
            await session.StopAsync(TestContext.Current.CancellationToken);
        }

        var heard = string.Join(" ", results.Where(r => r.Kind == SpeechResultKind.Final).Select(r => r.Text));
        TestContext.Current.TestOutputHelper?.WriteLine($"{results.Count(r => r.Kind == SpeechResultKind.Partial)} partial results; final: {heard}");
        Assert.DoesNotContain(results, r => r.Kind == SpeechResultKind.Error);
        Assert.Contains(results, r => r.Kind == SpeechResultKind.Partial);
        Assert.Contains(expected, heard, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes a sentence, followed by silence, as 16 kHz mono PCM. False when no voice speaks the language.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool Speak(string sentence, string language, string path)
    {
        dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
        try
        {
            var wanted = System.Globalization.CultureInfo.GetCultureInfo(language).LCID.ToString("X", System.Globalization.CultureInfo.InvariantCulture);
            dynamic voices = voice.GetVoices($"Language={wanted}", "");
            if (voices.Count == 0) return false;
            voice.Voice = voices.Item(0);
            stream.Format.Type = 18;            // 16 kHz, 16 bit, mono
            stream.Open(path, 3, false);        // create for writing
            voice.AudioOutputStream = stream;
            voice.Speak(sentence + "<silence msec=\"1500\"/>", 8); // the text contains XML
            stream.Close();
            return true;
        }
        finally
        {
            Marshal.FinalReleaseComObject(stream);
            Marshal.FinalReleaseComObject(voice);
        }
    }
}

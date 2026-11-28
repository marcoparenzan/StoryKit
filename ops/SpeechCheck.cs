#:package Microsoft.Playwright@1.65.1
#:property PublishAot=false
// Optional check of speech input in the installed Microsoft Edge, with the real speech service (it costs a few seconds
// of recognition). The microphone of the browser is replaced by a sentence spoken by a voice of Windows.
// The server must have an assistant and AzureSpeech configured with an Italian or English recognition language.
// Usage, from the repository root: dotnet run --file ops/SpeechCheck.cs -- <url> <outputFolder> [it-IT|en-US]
// Nothing is sent to the assistant. Exit code 0 means every check passed.
using Microsoft.Playwright;

if (!OperatingSystem.IsWindows()) return 2;
var (url, output) = (args[0], Path.GetFullPath(args[1]));
var language = args.Length > 2 ? args[2] : "it-IT";
Directory.CreateDirectory(output);
var (sentence, expected) = language.StartsWith("it", StringComparison.OrdinalIgnoreCase)
    ? ("Crea una nuova diapositiva quadrata con un titolo.", "quadrat")
    : ("Create a new square slide with a title.", "square");
var wave = Path.Combine(output, "spoken.wav");
if (!Speak(sentence, language, wave))
{
    Console.WriteLine($"Windows has no voice for {language}.");
    return 2;
}

var failures = 0;
var errors = new List<string>();
void Check(string name, bool ok, string detail = "")
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  {name}{(detail.Length > 0 ? ": " + detail : "")}");
}

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    Channel = "msedge", Headless = true,
    Args = ["--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", $"--use-file-for-fake-audio-capture={wave}%noloop"],
});
var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 }, Permissions = ["microphone"] });
var page = await context.NewPageAsync();
page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
page.PageError += (_, e) => errors.Add("page: " + e);
page.SetDefaultTimeout(20000);
await page.GotoAsync(url);
await page.WaitForSelectorAsync(".sp-toolbar");
await page.WaitForTimeoutAsync(1200);
if (await page.Locator(".sp-dialog").CountAsync() > 0) await page.Locator(".sp-dialog footer button:text-is('Later')").ClickAsync();
await page.Locator(".sp-toolbar button:text-is('✦ Assistant')").ClickAsync();

var microphone = page.Locator(".sp-microphone");
var draft = page.Locator(".sp-chat textarea");
await microphone.WaitForAsync();
Check("the microphone is offered", await microphone.IsEnabledAsync(), await microphone.GetAttributeAsync("title") ?? "");
await draft.FillAsync("Bozza:");
await microphone.ClickAsync();
await page.Locator("p.sp-listening[role=status]").WaitForAsync();
Check("listening is shown", await microphone.GetAttributeAsync("aria-pressed") == "true");
await page.ScreenshotAsync(new() { Path = Path.Combine(output, "listening.png") });
try
{
    await page.WaitForFunctionAsync("word => document.querySelector('.sp-chat textarea').value.toLowerCase().includes(word)", expected, new() { Timeout = 30000 });
}
catch (TimeoutException)
{
    Console.WriteLine("      nothing recognized in time");
}
var text = await draft.InputValueAsync();
Check("the words arrive in the draft after what was typed", text.StartsWith("Bozza:") && text.Contains(expected, StringComparison.OrdinalIgnoreCase), text);
await page.ScreenshotAsync(new() { Path = Path.Combine(output, "heard.png") });
await microphone.ClickAsync();
await page.Locator("p.sp-listening[role=status]").WaitForAsync(new() { State = WaitForSelectorState.Detached });
await page.WaitForTimeoutAsync(1000);
Check("stopping closes the microphone", await microphone.GetAttributeAsync("aria-pressed") == "false"
    && await page.Locator("p.sp-listening.error").CountAsync() == 0);
await draft.FillAsync(await draft.InputValueAsync() + " corretta");
Check("the draft can be corrected and nothing was sent",
    (await draft.InputValueAsync()).EndsWith(" corretta") && await page.Locator(".sp-message-bubble").CountAsync() == 0);

// A second round, closed together with the chat.
await microphone.ClickAsync();
await page.Locator("p.sp-listening[role=status]").WaitForAsync();
await page.Locator(".sp-chat button[title='Close the assistant']").ClickAsync();
await page.WaitForTimeoutAsync(1500);
await page.Locator(".sp-toolbar button:text-is('✦ Assistant')").ClickAsync();
await microphone.WaitForAsync();
Check("closing the chat stops listening", await microphone.GetAttributeAsync("aria-pressed") == "false");

foreach (var error in errors.Distinct().Take(10)) Console.WriteLine("  " + error);
Console.WriteLine($"failed {failures}, browser errors {errors.Count}, Edge {browser.Version}");
return failures == 0 && errors.Count == 0 ? 0 : 1;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static bool Speak(string sentence, string language, string path)
{
    dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
    dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream")!)!;
    var wanted = System.Globalization.CultureInfo.GetCultureInfo(language).LCID.ToString("X", System.Globalization.CultureInfo.InvariantCulture);
    dynamic voices = voice.GetVoices($"Language={wanted}", "");
    if (voices.Count == 0) return false;
    voice.Voice = voices.Item(0);
    stream.Format.Type = 18;            // 16 kHz, 16 bit, mono
    stream.Open(path, 3, false);        // create for writing
    voice.AudioOutputStream = stream;
    // Silence before, while the page starts listening, and after, so that the sentence is closed.
    voice.Speak("<silence msec=\"1500\"/>" + sentence + "<silence msec=\"3000\"/>", 8);
    stream.Close();
    return true;
}

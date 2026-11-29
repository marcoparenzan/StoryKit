#:package Microsoft.Playwright@1.65.1
#:property TargetFramework=net11.0-windows
#:property UseWPF=true
#:property UseWindowsForms=true
#:property PublishAot=false
// Drives the desktop application through the debugging port of its web view, and the question asked on closing and the
// file dialogs of Windows through UI Automation. A window opens on the screen: do not use it while the check runs.
// Usage, from the repository root, after "dotnet build src/StoryPoint.Desktop":
//   dotnet run --file ops/DesktopCheck.cs -- <StoryPoint.Desktop.exe> <outputFolder> [aiConfigFile]
// With a configuration file that has assistant and AzureSpeech settings, speech is checked too with the real service
// (a few seconds; nothing is sent to the assistant). Exit code 0 means every check passed.
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using Microsoft.Playwright;

const int Port = 9333;
// Positions of windows are read in the pixels of the screen.
Native.SetProcessDpiAwarenessContext(-4);
var (program, output) = (Path.GetFullPath(args[0]), Path.GetFullPath(args[1]));
var config = args.Length > 2 ? Path.GetFullPath(args[2]) : Path.Combine(output, "none.json");
var workspace = Path.Combine(output, "work");
Directory.CreateDirectory(workspace);
var sample = Path.Combine("docs", "format", "sample");
foreach (var source in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
{
    var target = Path.Combine(workspace, "sample", Path.GetRelativePath(sample, source));
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.Copy(source, target, overwrite: true);
}
var speaks = args.Length > 2;
var wave = Path.Combine(output, "spoken.wav");
if (speaks) speaks = Speak("Crea una nuova diapositiva quadrata con un titolo.", "it-IT", wave);

var passed = 0;
var failures = 0;
var errors = new List<string>();
using var playwright = await Playwright.CreateAsync();
Process? process = null;
IBrowser? browser = null;
IPage page = null!;

async Task Start()
{
    var info = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program)! };
    info.Environment["StoryPoint__Workspace"] = workspace;
    info.Environment["StoryPoint__Recovery"] = Path.Combine(output, "recovery");
    info.Environment["StoryPoint__AiConfigFile"] = config;
    info.Environment["WEBVIEW2_USER_DATA_FOLDER"] = Path.Combine(output, "webview");
    info.Environment["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] = $"--remote-debugging-port={Port}"
        + (speaks ? $" --use-fake-device-for-media-stream --use-file-for-fake-audio-capture=\"{wave}\"%noloop" : "");
    process = Process.Start(info)!;
    for (var attempt = 0; ; attempt++)
    {
        try
        {
            browser = await playwright.Chromium.ConnectOverCDPAsync($"http://127.0.0.1:{Port}");
            if (browser.Contexts.Count > 0 && browser.Contexts[0].Pages.Count > 0) break;
            await browser.CloseAsync();
        }
        catch (PlaywrightException) when (attempt < 60) { }
        if (attempt >= 60 || process.HasExited) throw new InvalidOperationException("The application did not open its page.");
        await Task.Delay(500);
    }
    page = browser.Contexts[0].Pages[0];
    page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
    page.PageError += (_, e) => errors.Add("page: " + e);
    page.SetDefaultTimeout(15000);
    await page.WaitForSelectorAsync(".sp-toolbar", new() { Timeout = 40000 });
    await page.WaitForTimeoutAsync(1500);
}

async Task Check(string name, Func<Task<bool>> test)
{
    try
    {
        if (await test()) { passed++; Console.WriteLine("ok    " + name); return; }
        Console.WriteLine("FAIL  " + name);
    }
    catch (Exception e)
    {
        Console.WriteLine($"FAIL  {name}: {e.Message.Split('\n')[0]}");
    }
    failures++;
    try { await page.ScreenshotAsync(new() { Path = Path.Combine(output, $"fail-{failures}.png") }); }
    catch (PlaywrightException) { }
}

async Task Press(string selector) { await page.Locator(selector).ClickAsync(); await page.WaitForTimeoutAsync(600); }
async Task Toolbar(string button)
{
    var selector = $".sp-toolbar button:text-is(\"{button}\")";
    // The tab holding the button is opened first.
    var panel = await page.Locator(selector).EvaluateAsync<string?>("e => e.closest('[data-panel]')?.dataset.panel ?? null");
    if (panel is not null && !await page.Locator(selector).IsVisibleAsync()) await Press($".sp-tabs button[data-tab='{panel}']");
    await Press(selector);
}
async Task Footer(string button) => await Press($".sp-dialog footer button:text-is(\"{button}\")");
async Task<string> CanvasText() => await page.EvaluateAsync<string>(
    "() => [...document.querySelectorAll('svg.sp-canvas text')].map(t => t.textContent).join('|')");
async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });

async Task<string> Status() => await page.Locator(".sp-status").InnerTextAsync();

// A dialog of Windows over the window of the application.
AutomationElement? FindDialog()
{
    var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.ProcessIdProperty, process!.Id));
    var dialog = new PropertyCondition(AutomationElement.ClassNameProperty, "#32770");
    foreach (AutomationElement window in windows)
    {
        if (window.Current.ClassName == "#32770") return window;
        if (window.FindFirst(TreeScope.Children, dialog) is { } owned) return owned;
    }
    return null;
}

// Types a path in the open dialog of Windows and accepts it; without a path the dialog is given up. The parts are found
// by their numbers, which do not depend on the language of the system. Returns the name the dialog proposed.
async Task<string?> Answer(string? path, string? shot = null)
{
    AutomationElement? dialog = null;
    for (var i = 0; i < 40 && (dialog = FindDialog()) is null; i++) await Task.Delay(300);
    if (dialog is null) { Console.WriteLine("      no dialog of Windows appeared"); return null; }
    await Task.Delay(1500);
    if (shot is not null) Native.Capture(dialog.Current.BoundingRectangle, Path.Combine(output, shot + ".png"));
    AutomationElement? Part(AutomationElement within, TreeScope scope, string id, params ControlType[] types) =>
        within.FindFirst(scope, new AndCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, id),
            new OrCondition([.. types.Select(t => new PropertyCondition(AutomationElement.ControlTypeProperty, t)), Condition.FalseCondition])));
    var proposed = "";
    var box = new[] { "1001", "1148", "1152" }.Select(id => Part(dialog, TreeScope.Descendants, id, ControlType.Edit)).FirstOrDefault(e => e is not null);
    if (box is not null) proposed = ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
    if (path is not null)
    {
        if (box is null) { Console.WriteLine("      the dialog has no name box"); return null; }
        ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(path);
        await Task.Delay(300);
    }
    // A folder dialog may first go into the typed folder and need a second answer.
    for (var attempt = 0; attempt < 3 && FindDialog() is { } open; attempt++)
    {
        if (Part(open, TreeScope.Children, path is null ? "2" : "1", ControlType.Button, ControlType.SplitButton) is not { } button) break;
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        for (var i = 0; i < 10 && FindDialog() is not null; i++) await Task.Delay(300);
    }
    await Task.Delay(1200);
    if (FindDialog() is not null) { Console.WriteLine("      the dialog stayed open"); return null; }
    return proposed;
}

async Task DiscardChanges()
{
    if (await page.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() > 0) await Footer("Discard changes");
}

// The question of the window is not part of the page: it is found and answered through UI Automation.
AutomationElement? FindButton(string text)
{
    var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.ProcessIdProperty, process!.Id));
    foreach (AutomationElement window in windows)
        if (window.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty, text))) is { } button)
            return button;
    return null;
}

async Task<AutomationElement?> WaitButton(string text)
{
    for (var i = 0; i < 30; i++)
    {
        if (FindButton(text) is { } found) return found;
        await Task.Delay(300);
    }
    return null;
}

// What the window would do at a point of the page: 1 click, 2 move the window, 20 its close button.
async Task<long> HitAsync(double x, double y)
{
    process!.Refresh();
    var window = process.MainWindowHandle;
    var scale = await page.EvaluateAsync<double>("() => devicePixelRatio");
    var origin = new Native.Point();
    Native.ClientToScreen(window, ref origin);
    var point = new Native.Point { X = origin.X + (int)(x * scale), Y = origin.Y + (int)(y * scale) };
    var target = window;
    while (true)
    {
        var local = point;
        Native.ScreenToClient(target, ref local);
        var child = Native.ChildWindowFromPointEx(target, local, 1 | 2);
        if (child == 0 || child == target) break;
        target = child;
    }
    return Native.SendMessage(target, 0x84, 0, (point.Y << 16) | (point.X & 0xFFFF));
}

async Task<bool> OneTitleBar()
{
    await page.WaitForTimeoutAsync(1500);
    process!.Refresh();
    var origin = new Native.Point();
    Native.ClientToScreen(process.MainWindowHandle, ref origin);
    // Nothing of the system or of MAUI is above the page.
    var above = await page.EvaluateAsync<double>("() => screenY * devicePixelRatio") - origin.Y;
    var at = await page.EvaluateAsync<double[]>("""
        () => { const c = s => { const r = document.querySelector(s).getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; };
                return [...c('.sp-titlebar .sp-spacer'), ...c('.sp-titlebar button'), innerWidth - 24, ...c('.sp-tabs button')]; }
        """);
    var (empty, save, close, tab) = (await HitAsync(at[0], at[1]), await HitAsync(at[2], at[3]), await HitAsync(at[4], at[1]), await HitAsync(at[5], at[6]));
    var ok = Math.Abs(above) <= 3 && empty == 2 && save == 1 && close == 20 && tab == 1;
    if (!ok) Console.WriteLine($"      above the page {above}px; empty {empty}, save {save}, close {close}, tab {tab}");
    return ok;
}

try
{
    await Start();

    await Check("the title bar of the editor is the only one, and moves the window", OneTitleBar);

    await Check("the title bar stays right when the window is maximized and restored", async () =>
    {
        process!.Refresh();
        var narrow = await page.EvaluateAsync<int>("() => innerWidth");
        Native.ShowWindow(process.MainWindowHandle, 3);
        var big = await OneTitleBar() && await page.EvaluateAsync<int>("() => innerWidth") > narrow;
        await Shot("40b-desktop-maximized");
        Native.ShowWindow(process.MainWindowHandle, 9);
        return big && await OneTitleBar();
    });

    await Check("under a dialog the title bar does not move the window", async () =>
    {
        var at = await page.EvaluateAsync<double[]>("() => { const r = document.querySelector('.sp-titlebar .sp-spacer').getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; }");
        await Toolbar("Find…"); await page.WaitForTimeoutAsync(600);
        var under = await HitAsync(at[0], at[1]);
        await Footer("Close"); await page.WaitForTimeoutAsync(600);
        var after = await HitAsync(at[0], at[1]);
        if (under != 1 || after != 2) Console.WriteLine($"      under {under}, after {after}");
        return under == 1 && after == 2;
    });

    await Check("the editor is shown by the web view", async () =>
    {
        await Shot("40-desktop");
        return await page.Locator("svg.sp-canvas").CountAsync() == 1;
    });

    await Check("the application serves the fonts", async () => await page.EvaluateAsync<bool>(
        "async () => (await document.fonts.load(\"20px 'SP DejaVu Sans'\")).length > 0"));

    await Check("text is inserted and edited", async () =>
    {
        await Toolbar("Text");
        var box = await page.Locator("svg.sp-canvas > g > g[data-id]").First.BoundingBoxAsync();
        await page.Mouse.DblClickAsync(box!.X + box.Width / 2, box.Y + box.Height / 2); await page.WaitForTimeoutAsync(600);
        await page.Keyboard.PressAsync("Control+a");
        await page.Keyboard.TypeAsync("Desktop text");
        await page.Keyboard.PressAsync("Escape"); await page.WaitForTimeoutAsync(600);
        return (await CanvasText()).Contains("Desktop text");
    });

    await Check("the sample opens and its picture is served", async () =>
    {
        await Toolbar("Open…");
        if (await Answer(Path.Combine(workspace, "sample", "story.yaml"), "39-desktop-open") is null) return false;
        await DiscardChanges();
        await Press(".sp-thumbnail >> nth=1");
        var href = await page.Locator("svg.sp-canvas image").First.GetAttributeAsync("href");
        var served = await page.EvaluateAsync<string>("async u => { const r = await fetch(u); return r.status + ' ' + r.headers.get('content-type'); }", href);
        var size = await page.EvaluateAsync<int>("u => new Promise(done => { const i = new Image(); i.onload = () => done(i.naturalWidth); i.onerror = () => done(0); i.src = u; })", href);
        if (served != "200 image/png" || size == 0) Console.WriteLine($"      {href}: {served}, width {size}");
        return served == "200 image/png" && size > 0;
    });

    await Check("a code block runs in the worker after approval", async () =>
    {
        await Press(".sp-thumbnail >> nth=0");
        await Press("svg.sp-canvas g[data-id='obj-code']");
        await Press(".sp-properties button:text-is('▶ Run…')");
        await page.Locator(".sp-dialog footer button.primary").ClickAsync();
        await page.Locator(".sp-dialog h2:text-is('Script finished')").WaitForAsync(new() { Timeout = 40000 });
        await Footer("Close");
        return (await CanvasText()).Split('|').Contains("42");
    });

    await Check("the code editor works in the web view", async () =>
    {
        await Toolbar("Scripts…");
        await page.Locator(".sp-code-editor[data-ready='true'] .view-lines").WaitForAsync(new() { Timeout = 20000 });
        await page.WaitForTimeoutAsync(800);
        var colors = await page.EvaluateAsync<int>(
            "() => new Set([...document.querySelectorAll('.sp-code-editor .view-line span span')].map(s => getComputedStyle(s).color)).size");
        await Shot("40a-desktop-monaco");
        await Footer("Close");
        return colors >= 2;
    });

    await Check("the presentation fills the screen and ends", async () =>
    {
        await Toolbar("From start"); await page.WaitForTimeoutAsync(1500);
        var full = await page.EvaluateAsync<bool>("() => !!document.fullscreenElement && Math.abs(innerWidth - screen.width) < 2 && Math.abs(innerHeight - screen.height) < 2");
        await Shot("41-desktop-presentation");
        await page.Keyboard.PressAsync("Escape"); await page.WaitForTimeoutAsync(1200);
        if (await page.Locator(".sp-presentation").CountAsync() > 0) { await page.Keyboard.PressAsync("Escape"); await page.WaitForTimeoutAsync(800); }
        var back = await page.EvaluateAsync<bool>("() => !document.fullscreenElement && innerHeight < screen.height");
        if (!full || !back) Console.WriteLine($"      full {full}, back {back}");
        return full && back && await page.Locator(".sp-presentation").CountAsync() == 0;
    });

    await Check("after the presentation the title bar is the same", OneTitleBar);

    await Check("giving up the save dialog changes nothing", async () =>
    {
        await Toolbar("Save as…");
        var proposed = await Answer(null);
        return proposed is not null && (await Status()).Contains("sample — unsaved changes")
            && await page.Locator(".sp-dialog").CountAsync() == 0;
    });

    await Check("save as writes where the dialog of Windows says, starting beside the document", async () =>
    {
        await Toolbar("Save as…");
        // A name without a folder lands where the dialog started.
        var proposed = await Answer("from-dialog", "39a-desktop-save");
        var file = Path.Combine(workspace, "from-dialog.storypoint");
        var status = await Status();
        var ok = proposed?.StartsWith("sample") == true && File.Exists(file) && status.Contains(file) && !status.Contains("unsaved changes");
        if (!ok) Console.WriteLine($"      proposed '{proposed}', status {status}");
        return ok;
    });

    await Check("save as folder writes in the chosen folder", async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(output, "as-folder")).FullName;
        await Toolbar("Save as folder…");
        return await Answer(folder, "39b-desktop-folder") is not null && File.Exists(Path.Combine(folder, "story.yaml"))
            && (await Status()).Contains(folder);
    });

    await Check("a .storypoint file is opened with the dialog of Windows", async () =>
    {
        await Toolbar("Open…");
        if (await Answer(Path.Combine(workspace, "from-dialog.storypoint")) is null) return false;
        return (await Status()).Contains("Opened from-dialog.storypoint") && await page.Locator(".sp-thumbnail").CountAsync() == 2;
    });

    await Check("a PDF is saved where the dialog says", async () =>
    {
        await Toolbar("Pages");
        await page.Locator("button:text-is('Export PDF')").ClickAsync();
        var file = Path.Combine(output, "exports", "pages.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var proposed = await Answer(file);
        await Toolbar("Editor");
        return proposed?.StartsWith("Format sample") == true && File.Exists(file) && File.ReadAllBytes(file).AsSpan(0, 4).SequenceEqual("%PDF"u8);
    });

    await Check("PowerPoint is saved where the dialog says and imported", async () =>
    {
        await Toolbar("PowerPoint…");
        await page.Locator(".sp-dialog button:text-is('Export .pptx')").ClickAsync();
        var file = Path.Combine(output, "exports", "slides.pptx");
        if (await Answer(file) is null || !File.Exists(file)) return false;
        using (var zip = ZipFile.OpenRead(file))
            if (zip.GetEntry("ppt/presentation.xml") is null) return false;
        await page.Locator(".sp-dialog .sp-file input").SetInputFilesAsync(file);
        await page.WaitForTimeoutAsync(1500);
        await DiscardChanges();
        await page.Locator(".sp-dialog h2:text-is('PowerPoint')").WaitForAsync();
        await Footer("Close");
        return await page.Locator(".sp-thumbnail").CountAsync() == 2 && (await Status()).Contains("not saved yet");
    });

    await Check("saving a document without a name asks for a file", async () =>
    {
        await Press(".sp-titlebar button:text-is('Save')");
        var file = Path.Combine(output, "exports", "imported.storypoint");
        var proposed = await Answer(file);
        return proposed is { Length: > 0 } && File.Exists(file) && (await Status()).Contains("imported.storypoint");
    });

    await Check("slides of a file chosen with the dialog of Windows are composed on new pages", async () =>
    {
        // Outside the documents folder: only the desktop application may read it again.
        var other = Path.Combine(output, "exports", "other.storypoint");
        File.Copy(Path.Combine(workspace, "from-dialog.storypoint"), other, overwrite: true);
        await Toolbar("New pages…"); await page.WaitForTimeoutAsync(600);
        await Footer("Create");
        await DiscardChanges(); await page.WaitForTimeoutAsync(600);
        await Toolbar("Import slides…"); await page.WaitForTimeoutAsync(600);
        await page.Locator(".sp-source-panel button:text-is('Choose file…')").ClickAsync();
        if (await Answer(other) is null) return false;
        await Press(".sp-source-panel .sp-choose-slides button >> nth=0");
        await page.Locator(".sp-source-panel .sp-choose-slides button").Nth(1)
            .DragToAsync(page.Locator(".sp-stage"));
        await page.WaitForTimeoutAsync(800);
        var copies = await page.Locator("svg.sp-canvas > g > g[data-id]").CountAsync();
        await Press("svg.sp-canvas > g > g[data-id] >> nth=0");
        await Press("svg.sp-canvas > g > g[data-id] >> nth=1");
        await Press(".sp-source-panel button[title='Close the panel']");
        await page.Keyboard.PressAsync("Control+a"); await page.WaitForTimeoutAsync(600);
        await Press(".sp-properties button:text-is('Update from original')");
        var status = await Status();
        await Shot("43-desktop-composed");
        if (copies != 2 || !status.Contains("2 slides already up to date")) Console.WriteLine($"      {copies} copies, {status}");
        await Press(".sp-titlebar button:text-is('Save')");
        var file = Path.Combine(output, "exports", "composed.storypoint");
        return await Answer(file) is not null && copies == 2 && status.Contains("2 slides already up to date")
            && File.Exists(file) && (await Status()).Contains("composed.storypoint");
    });

    if (speaks)
        await Check("speech reaches the draft through the microphone of the web view", async () =>
        {
            await Toolbar("Assistant");
            var microphone = page.Locator(".sp-microphone");
            await microphone.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('.sp-chat textarea').value.toLowerCase().includes('quadrat')", null, new() { Timeout = 30000 });
            var heard = await page.Locator(".sp-chat textarea").InputValueAsync();
            await Shot("42-desktop-speech");
            await microphone.ClickAsync(); await page.WaitForTimeoutAsync(1500);
            Console.WriteLine("      " + heard);
            var idle = await microphone.GetAttributeAsync("aria-pressed") == "false";
            await Press(".sp-chat button[title='Close the assistant']");
            return idle && await page.Locator(".sp-message-bubble").CountAsync() == 0;
        });

    await Check("closing with unsaved changes asks, and can be given up", async () =>
    {
        await page.Locator("button[title='Add slide']").ClickAsync(); await page.WaitForTimeoutAsync(800);
        process!.Refresh();
        process.CloseMainWindow();
        var keep = await WaitButton("Keep editing");
        if (keep is null) { Console.WriteLine("      no question found"); return false; }
        ((InvokePattern)keep.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        await Task.Delay(1500);
        return !process.HasExited && await page.Locator(".sp-thumbnail").CountAsync() == 3;
    });

    await Check("closing anyway ends the application and keeps a recovery copy", async () =>
    {
        process!.Refresh();
        process.CloseMainWindow();
        var leave = await WaitButton("Close anyway");
        if (leave is null) { Console.WriteLine("      no question found"); return false; }
        ((InvokePattern)leave.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(limit.Token);
        return Directory.EnumerateFiles(Path.Combine(output, "recovery"), "*", SearchOption.AllDirectories).Any();
    });

    await browser!.CloseAsync();
    await Start();

    await Check("the next start offers the unsaved work", async () =>
    {
        var offered = await page.Locator(".sp-dialog h2:text-is('Unsaved work')").CountAsync() == 1;
        await Shot("43-desktop-recovery");
        await Press(".sp-dialog li button:text-is('Delete')");
        await Footer("Later");
        return offered;
    });

    await Check("closing without changes does not ask", async () =>
    {
        process!.Refresh();
        process.CloseMainWindow();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(limit.Token);
        return true;
    });
}
finally
{
    // Only the process started here is ever ended.
    if (process is { HasExited: false })
    {
        process.Kill(entireProcessTree: true);
        Console.WriteLine("The application was still running and was ended.");
    }
}

foreach (var error in errors.Distinct().Take(10)) Console.WriteLine("  " + error);
Console.WriteLine($"passed {passed}, failed {failures}, page errors {errors.Count}");
return failures == 0 && errors.Count == 0 ? 0 : 1;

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
    voice.Speak("<silence msec=\"1500\"/>" + sentence + "<silence msec=\"3000\"/>", 8);
    stream.Close();
    return true;
}

static class Native
{
    public static void Capture(System.Windows.Rect area, string path)
    {
        using var picture = new System.Drawing.Bitmap((int)area.Width, (int)area.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(picture))
            graphics.CopyFromScreen((int)area.X, (int)area.Y, 0, 0, picture.Size);
        picture.Save(path);
    }

    public struct Point { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(nint value);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(nint window, ref Point point);
    [DllImport("user32.dll")] public static extern nint ChildWindowFromPointEx(nint parent, Point point, uint flags);
    [DllImport("user32.dll")] public static extern nint SendMessage(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint window, int command);
}

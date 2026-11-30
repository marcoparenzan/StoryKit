#:package Microsoft.Playwright@1.65.1
#:property PublishAot=false
// Drives StoryWords in the installed Microsoft Edge, against a server that uses the test assistant (no model, no cost).
// Usage: dotnet run --file ops/WordsSmoke.cs -- <url> <ideasFolder> <screenshotFolder>
// Start the server with ASPNETCORE_ENVIRONMENT=Development, StoryWords__TestAssistant=true and an empty
// StoryWords__Folder. No browser is downloaded. Exit code 0 means every check passed.
using Microsoft.Playwright;

var (url, folder, output) = (args[0], args[1], args[2]);
Directory.CreateDirectory(output);
var failures = 0;
var passed = 0;
var errors = new List<string>();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 880 } });
page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
page.PageError += (_, e) => errors.Add("page: " + e);
var outside = new List<string>();
page.Request += (_, r) =>
{
    if (Uri.TryCreate(r.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ws" or "wss" && u.Authority != new Uri(url).Authority)
        outside.Add(r.Url);
};
page.SetDefaultTimeout(10000);
await page.GotoAsync(url);
await page.WaitForSelectorAsync(".sw-welcome");
await page.WaitForTimeoutAsync(1000);

async Task Settle() => await page.WaitForTimeoutAsync(500);
async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });
async Task Press(string selector) { await page.Locator(selector).First.ClickAsync(); await Settle(); }
ILocator Themes() => page.Locator(".sw-theme");
ILocator Messages() => page.Locator(".sw-message:not(.sw-writing)");
ILocator Box() => page.Locator("textarea[data-composer]");
async Task<string> Status() => await page.Locator(".sp-status").InnerTextAsync();
string Idea() => Path.Combine(folder, "A school museum");
async Task Answered(int messages) => await page.WaitForFunctionAsync(
    "n => document.querySelectorAll('.sw-message:not(.sw-writing)').length === n && !document.querySelector('.sw-writing')", messages);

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
    await Shot("fail-" + failures);
}

await Check("a new idea is created, saved and shown with its first theme", async () =>
{
    await Shot("01-welcome");
    await page.Locator(".sw-welcome input").FillAsync("A school museum");
    await Press(".sw-welcome button[type=submit]");
    return await Themes().CountAsync() == 1 && File.Exists(Path.Combine(Idea(), "words.yaml")) && (await Status()).Contains("saved");
});

await Check("sub-themes are added and renamed in the tree", async () =>
{
    // A new theme opens with its name ready to be written.
    await Press(".sw-actions button:text-is('＋ Sub-theme')");
    await page.Locator(".sw-rename").FillAsync("Rooms"); await page.Locator(".sw-rename").PressAsync("Enter"); await Settle();
    await Press(".sw-actions button:text-is('＋ Beside')");
    await page.Locator(".sw-rename").FillAsync("Cash"); await page.Locator(".sw-rename").PressAsync("Enter"); await Settle();
    // Escape gives a name up; a double click renames.
    await page.Locator(".sw-theme.current .sw-name").DblClickAsync(); await Settle();
    await page.Locator(".sw-rename").FillAsync("Nothing"); await page.Locator(".sw-rename").PressAsync("Escape"); await Settle();
    var kept = (await page.Locator(".sw-theme .sw-title").AllInnerTextsAsync()).Contains("Cash");
    await page.Locator(".sw-theme.current .sw-name").DblClickAsync(); await Settle();
    await page.Locator(".sw-rename").FillAsync("Money"); await page.Locator(".sw-rename").PressAsync("Enter"); await Settle();
    var names = await page.Locator(".sw-theme .sw-title").AllInnerTextsAsync();
    return kept && names.SequenceEqual(["A school museum", "Rooms", "Money"]) && await page.Locator(".sw-rename").CountAsync() == 0;
});

await Check("Enter sends, the answer appears while written, and the hash word classifies", async () =>
{
    await Press(".sw-name:has-text('Rooms')");
    await Box().FillAsync("How many rooms do we need? #question #space");
    await Box().PressAsync("Enter");
    await page.Locator(".sw-writing").WaitForAsync();
    await Shot("02-writing");
    await Answered(2);
    var answer = await Messages().Nth(1).InnerTextAsync();
    var type = await page.Locator(".sw-panel select[aria-label='Class']").InputValueAsync();
    var tags = await page.Locator(".sw-panel input[aria-label='Tags']").InputValueAsync();
    await Shot("03-answered");
    return answer.Contains("Test answer to") && answer.Contains("test assistant") && type == "question" && tags == "space"
        && await Box().InputValueAsync() == "" && File.ReadAllText(Directory.GetFiles(Path.Combine(Idea(), "themes"))[0]).Contains("How many rooms");
});

await Check("a proposal is accepted and becomes a sub-theme", async () =>
{
    await Press(".sw-proposal button:text-is('Accept')");
    var added = await page.Locator(".sw-name:has-text('Proposed by the test')").CountAsync() == 1;
    return added && await page.Locator(".sw-proposal").CountAsync() == 0;
});

await Check("a file is attached, listed in what is sent, and sent", async () =>
{
    var file = Path.Combine(output, "machines.csv");
    await File.WriteAllTextAsync(file, "name,year\nZX Spectrum,1982\n");
    await page.Locator(".sw-composer input[type=file]").SetInputFilesAsync(file); await Settle();
    var listed = (await page.Locator(".sw-context").InnerTextAsync()).Contains("File: machines.csv");
    await Shot("04-attached");
    await Box().FillAsync("Which machines are these?");
    await Press(".sw-composer button[data-send]");
    await Answered(4);
    return listed && (await Messages().Nth(3).InnerTextAsync()).Contains("Files received: 1")
        && Directory.GetFiles(Path.Combine(Idea(), "attachments")).Length == 1;
});

await Check("a summary is written and goes to the themes below", async () =>
{
    await Press(".sw-panel button:text-is('Summarize')");
    await page.WaitForFunctionAsync("() => document.querySelector('.sw-panel textarea').value.includes('Test summary')");
    await Press(".sw-name:has-text('Proposed by the test')");
    var parts = await page.Locator(".sw-context").InnerTextAsync();
    var draft = await Box().InputValueAsync();
    return parts.Contains("Above: Rooms") && parts.Contains("its summary") && draft == "Develop what the test proposed.";
});

await Check("a sub-theme starts from words selected in a message", async () =>
{
    await Press(".sw-name:has-text('Rooms')");
    await page.EvaluateAsync("""
        () => { const text = document.querySelectorAll('.sw-message .sw-text')[0].firstChild;
                const range = document.createRange(); range.setStart(text, 0); range.setEnd(text, 8);
                const selection = document.getSelection(); selection.removeAllRanges(); selection.addRange(range); }
        """);
    await Messages().First.Locator("button:text-is('Start sub-theme')").ClickAsync(); await Settle();
    return await page.Locator(".sw-theme.current .sw-title").InnerTextAsync() == "How many" && (await Box().InputValueAsync()).Contains("About \"How many\"");
});

await Check("a theme is dragged under another and its answers are marked", async () =>
{
    await page.Locator(".sw-theme:has(.sw-title:text-is('Rooms'))").DragToAsync(page.Locator(".sw-theme:has(.sw-title:text-is('Money'))"));
    await Settle();
    await Press(".sw-name:has-text('Rooms')");
    var level = await page.Locator(".sw-theme.current").GetAttributeAsync("aria-level");
    var marked = await page.Locator(".sw-message .sw-moved").CountAsync();
    await Shot("05-moved");
    await page.Locator(".sp-titlebar button:has-text('Undo')").ClickAsync(); await Settle();
    return level == "3" && marked == 2 && await page.Locator(".sw-message .sw-moved").CountAsync() == 0;
});

await Check("the tree is filtered by class", async () =>
{
    await page.Locator(".sw-filter select").SelectOptionAsync("question"); await Settle();
    var listed = await page.Locator(".sw-theme .sw-title").AllInnerTextsAsync();
    await page.Locator(".sw-filter select").SelectOptionAsync(""); await Settle();
    return listed.SequenceEqual(["A school museum", "Rooms"]) && await Themes().CountAsync() == 5;
});

await Check("classes are edited", async () =>
{
    await Press(".sp-titlebar button:text-is('Classes…')");
    await Press(".sp-dialog button:text-is('Add a class')");
    await page.Locator(".sp-dialog input[aria-label='Name of the class']").Last.FillAsync("Experiment");
    await Shot("06-classes");
    await Press(".sp-dialog footer button:text-is('Apply')");
    return (await page.Locator(".sw-panel select[aria-label='Class'] option").AllInnerTextsAsync()).Contains("Experiment");
});

await Check("a theme is deleted after a question and comes back with undo", async () =>
{
    await Press(".sw-name:has-text('Money')");
    await Press(".sw-actions button[aria-label='Delete theme']");
    await Press(".sp-dialog footer button:text-is('Delete')");
    var gone = await page.Locator(".sw-name:has-text('Money')").CountAsync() == 0;
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return gone && await page.Locator(".sw-name:has-text('Money')").CountAsync() == 1;
});

await Check("the idea is listed again and reopens with everything", async () =>
{
    await Press(".sp-titlebar button:text-is('Ideas')");
    await Shot("07-ideas");
    await Press(".sp-list button:has(strong:text-is('A school museum'))");
    await Press(".sw-name:has-text('Rooms')");
    await Shot("08-reopened");
    return await Themes().CountAsync() == 5 && await Messages().CountAsync() == 4;
});

await Check("a change made outside is noticed before writing over it", async () =>
{
    var file = Directory.GetFiles(Path.Combine(Idea(), "themes")).First(f => File.ReadAllText(f).Contains("How many rooms"));
    File.WriteAllText(file, File.ReadAllText(file).Replace("How many rooms", "How many halls"));
    await page.Locator(".sw-panel input[aria-label='Tags']").FillAsync("space, outside");
    await page.Locator(".sw-panel input[aria-label='Tags']").PressAsync("Tab"); await Settle();
    var asked = await page.Locator(".sp-status button:text-is('Read it again')").CountAsync() == 1;
    await Shot("09-outside");
    await Press(".sp-status button:text-is('Read it again')");
    return asked && (await Messages().First.InnerTextAsync()).Contains("How many halls");
});

await Check("a second window is told, can take the idea over, and the first goes back to its list", async () =>
{
    var other = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 880 } });
    other.PageError += (_, e) => errors.Add("page: " + e);
    await other.GotoAsync(url);
    await other.WaitForSelectorAsync(".sw-welcome");
    await other.WaitForTimeoutAsync(1000);
    await other.Locator(".sp-list button:has(strong:text-is('A school museum'))").ClickAsync();
    await other.Locator(".sw-held").WaitForAsync();
    await other.ScreenshotAsync(new() { Path = Path.Combine(output, "10-held.png") });
    await other.Locator(".sw-held button:text-is('Open it here')").ClickAsync();
    await other.Locator(".sw-tree").WaitForAsync();
    await page.Locator(".sw-welcome").WaitForAsync();
    await Shot("11-taken");
    var told = (await Status()).Contains("go on there");
    await other.CloseAsync();
    return told;
});

await Check("every file comes from the server itself", () =>
{
    foreach (var address in outside.Distinct().Take(5)) Console.WriteLine("      " + address);
    return Task.FromResult(outside.Count == 0);
});

Console.WriteLine($"passed {passed}, failed {failures}, browser errors {errors.Count}, Edge {browser.Version}");
foreach (var error in errors.Distinct().Take(20)) Console.WriteLine("  " + error);
return failures == 0 && errors.Count == 0 ? 0 : 1;

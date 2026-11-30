#:package Microsoft.Playwright@1.65.1
#:property PublishAot=false
// Drives StoryImages in the installed Microsoft Edge, against a server that uses the test models (no service, no cost).
// Usage: dotnet run --file ops/ImagesSmoke.cs -- <url> <setsFolder> <outputFolder>
// Start the server with ASPNETCORE_ENVIRONMENT=Development, StoryImages__TestModels=true and an empty
// StoryImages__Library. No browser is downloaded. Exit code 0 means every check passed.
using Microsoft.Playwright;

var (url, library, output) = (args[0], args[1], args[2]);
Directory.CreateDirectory(output);
var failures = 0;
var passed = 0;
var errors = new List<string>();

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 } });
page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
page.PageError += (_, e) => errors.Add("page: " + e);
var outside = new List<string>();
page.Request += (_, r) =>
{
    if (Uri.TryCreate(r.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ws" or "wss" && u.Authority != new Uri(url).Authority)
        outside.Add(r.Url);
};
page.SetDefaultTimeout(10000);

// A folder of pictures made earlier: two characters, drawn by the browser itself.
var source = Path.Combine(output, "source");
var drawing = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 512, Height = 512 } });
async Task Draw(string file, int head)
{
    var path = Path.Combine(source, file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await drawing.SetContentAsync($"<body style='margin:0;background:#fff'><svg width='512' height='512'><circle cx='256' cy='150' r='{head}' fill='#000'/><rect x='196' y='240' width='120' height='200' fill='#000'/></svg></body>");
    await drawing.ScreenshotAsync(new() { Path = path });
}
await Draw("poses/marco/v5/marco-in-piedi-neutro.png", 70);
await Draw("poses/marco/v5/marco-saluta.png", 60);
await Draw("poses/anna/v5/anna-in-piedi-neutro.png", 50);
await File.WriteAllTextAsync(Path.Combine(source, "poses", "marco", "POSES.md"), "- [x] in-piedi-neutro\n- [x] saluta\n- [ ] pensa\n");
await File.WriteAllTextAsync(Path.Combine(source, "poses", "CATALOG.md"), "## Regole di produzione\n\nInchiostro in bianco e nero.\n");
string[] Snapshot() => [.. Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Order().Select(f => $"{f} {new FileInfo(f).Length} {File.GetLastWriteTimeUtc(f):O}")];
var before = Snapshot();
var attachment = Path.Combine(output, "gesture.png");
await drawing.SetContentAsync("<body style='margin:0;background:#fff'><svg width='512' height='512'><path d='M100 400L400 100' stroke='#000' stroke-width='40'/></svg></body>");
await drawing.ScreenshotAsync(new() { Path = attachment });
await drawing.CloseAsync();

await page.GotoAsync(url);
await page.WaitForSelectorAsync(".si-welcome");
await page.WaitForTimeoutAsync(1000);

async Task Settle() => await page.WaitForTimeoutAsync(600);
async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });
async Task Press(string selector) { await page.Locator(selector).First.ClickAsync(); await Settle(); }
async Task Footer(string button) => await Press($".sp-dialog footer button:text-is(\"{button}\")");
ILocator Tile(string pose) => page.Locator($".si-pose[data-pose='{pose}']");
async Task Made() => await page.WaitForFunctionAsync("() => document.querySelector('.sp-status .sp-message')?.textContent.includes('picture(s) made')", null, new() { Timeout = 30000 });
(int, int) Size(string file)
{
    var header = File.ReadAllBytes(file).AsSpan(16, 8);
    return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[4..]));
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
    await Shot("fail-" + failures);
}

await Check("sets are made from an earlier folder, which is only read", async () =>
{
    await Shot("01-welcome");
    await Press(".sp-titlebar button:text-is('From a folder…')");
    await page.Locator(".sp-dialog input[aria-label='Source folder']").FillAsync(source);
    await Press(".sp-dialog button:text-is('Look')");
    await Press(".sp-dialog button:text-is('All')");
    var rules = await page.Locator(".sp-dialog textarea").InputValueAsync();
    await Shot("02-from-folder");
    await Footer("Create 2 sets");
    return rules.Contains("bianco e nero") && await page.Locator(".si-welcome .sp-list li").CountAsync() == 2
        && File.Exists(Path.Combine(library, "marco", "references", "marco-in-piedi-neutro.png")) && Snapshot().SequenceEqual(before);
});

await Check("a set shows its reference and the poses still missing", async () =>
{
    await Press(".sp-list button:has(strong:text-is('marco'))");
    await Shot("03-set");
    return await page.Locator(".si-references figure img").CountAsync() == 1 && await page.Locator(".si-pose[data-state='missing']").CountAsync() == 3;
});

await Check("describing in the chat with an attachment gives a picture to ask for", async () =>
{
    await page.Locator(".si-composer input[type=file]").SetInputFilesAsync(attachment); await Settle();
    await page.Locator("textarea[data-composer]").FillAsync("A pose where he waves, like this");
    await page.Locator("textarea[data-composer]").PressAsync("Enter");
    await page.Locator(".si-request button:text-is('Generate…')").WaitForAsync();
    await Settle();
    await Shot("04-chat");
    var answer = await page.Locator(".si-message").Nth(1).InnerTextAsync();
    return answer.Contains("Files received: 1") && answer.Contains("waves") && await Tile("waves").GetAttributeAsync("data-state") == "missing"
        && await page.Locator(".si-attached img").CountAsync() == 1;
});

await Check("before generating, what is sent is shown, and nothing is made until confirmed", async () =>
{
    await Press(".si-request button:text-is('Generate…')");
    var shown = await page.Locator(".sp-dialog").InnerTextAsync();
    await Shot("05-confirm");
    var references = await page.Locator(".sp-dialog .si-plan figure").CountAsync();
    await Footer("Cancel");
    var none = !Directory.Exists(Path.Combine(library, "marco", ".storyimages"));
    return shown.Contains("1 request(s) to test image model") && shown.Contains("costs money") && shown.Contains("Inchiostro") && references == 2 && none;
});

await Check("a confirmed picture arrives as a candidate and is approved", async () =>
{
    await Press(".si-request button:text-is('Generate…')");
    await Footer("Generate");
    await Made(); await Settle();
    var review = await Tile("waves").GetAttributeAsync("data-state") == "review";
    await Tile("waves").ClickAsync(); await Settle();
    await Shot("06-candidate");
    await Press(".sp-dialog button:text-is('Approve')");
    await Footer("Close");
    await Shot("07-approved");
    var file = Path.Combine(library, "marco", "poses", "marco-waves.png");
    return review && await Tile("waves").GetAttributeAsync("data-state") == "approved" && File.Exists(file) && Size(file) == (1024, 1024);
});

await Check("a chosen size is respected, also when asked without the assistant", async () =>
{
    await page.Locator(".si-composer select[aria-label='Size']").SelectOptionAsync("1536x1024"); await Settle();
    await page.Locator(".si-composer input[aria-label='Width']").FillAsync("800"); await page.Locator(".si-composer input[aria-label='Width']").PressAsync("Tab"); await Settle();
    await page.Locator("textarea[data-composer]").FillAsync("Thinking, hand on the chin");
    await page.Locator("input[aria-label='Pose of the picture']").FillAsync("pensa"); await Settle();
    await Press(".si-direct button:text-is('Generate…')");
    await Footer("Generate");
    await page.WaitForFunctionAsync("() => document.querySelector(\".si-pose[data-pose='pensa']\")?.dataset.state === 'review'", null, new() { Timeout = 30000 });
    var made = Directory.GetFiles(Path.Combine(library, "marco", ".storyimages", "candidates"), "pensa*.png");
    return made.Length == 1 && Size(made[0]) == (800, 1024);
});

await Check("a picture is asked again with a correction and rejected", async () =>
{
    await Tile("pensa").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog input[aria-label='What should be different']").FillAsync("both hands visible"); await Settle();
    await Press(".sp-dialog button:text-is('Generate again…')");
    var prompt = await page.Locator(".sp-dialog pre").InnerTextAsync();
    await Footer("Generate");
    await Made(); await Settle();
    await Tile("pensa").ClickAsync(); await Settle();
    var versions = await page.Locator(".sp-dialog .si-version").CountAsync();
    await Press(".sp-dialog button:text-is('Reject')");
    await Shot("08-versions");
    await Footer("Close");
    return prompt.Contains("Correction: both hands visible") && versions == 2
        && Directory.GetFiles(Path.Combine(library, "marco", ".storyimages", "rejected"), "*.png").Length == 1;
});

await Check("the description of the set is edited and an index sheet is made", async () =>
{
    await Press(".sp-titlebar button:text-is('Set…')");
    await page.Locator(".sp-dialog textarea[aria-label='Description']").FillAsync("Glasses and a turtleneck.");
    await Shot("09-set-dialog");
    await Footer("Apply");
    await Press(".sp-titlebar button:text-is('Index sheet')");
    var shown = await page.Locator("img.si-sheet").EvaluateAsync<int>("i => i.complete ? i.naturalWidth : new Promise(done => i.onload = () => done(i.naturalWidth))");
    await Shot("10-index");
    await Footer("Close");
    return shown > 300 && File.ReadAllText(Path.Combine(library, "marco", "set.yaml")).Contains("turtleneck")
        && File.Exists(Path.Combine(library, "marco", "index", "index.png"));
});

await Check("a similar character is created with the style of this one", async () =>
{
    await Press(".si-request:has(strong:text-is('New set: Colleague')) button:text-is('Create')");
    await Shot("11-similar");
    var figures = await page.Locator(".si-references figure figcaption").AllInnerTextsAsync();
    return (await page.Locator(".si-name").InnerTextAsync()) == "Colleague" && figures.Count == 1 && figures[0].Contains("style")
        && File.Exists(Path.Combine(library, "colleague", "set.yaml"));
});

await Check("the sets are listed again and the source is as it was", async () =>
{
    await Press(".sp-titlebar button:text-is('Sets')");
    await Shot("12-sets");
    return await page.Locator(".si-welcome .sp-list li").CountAsync() == 3 && Snapshot().SequenceEqual(before);
});

await Check("every file comes from the server itself", () =>
{
    foreach (var address in outside.Distinct().Take(5)) Console.WriteLine("      " + address);
    return Task.FromResult(outside.Count == 0);
});

Console.WriteLine($"passed {passed}, failed {failures}, browser errors {errors.Count}, Edge {browser.Version}");
foreach (var error in errors.Distinct().Take(20)) Console.WriteLine("  " + error);
return failures == 0 && errors.Count == 0 ? 0 : 1;

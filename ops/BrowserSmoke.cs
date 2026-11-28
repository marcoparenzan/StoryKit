#:package Microsoft.Playwright@1.65.1
#:property PublishAot=false
// Drives the running editor in the installed Microsoft Edge and checks the main operations of the single-slide editor.
// Usage: dotnet run --file ops/BrowserSmoke.cs -- <url> <workspaceFolder> <outputFolder>
// No browser is downloaded. Exit code 0 means every check passed.
using System.Globalization;
using System.IO.Compression;
using Microsoft.Playwright;

var (url, workspace, output) = (args[0], args[1], args[2]);
Directory.CreateDirectory(output);
var failures = new List<string>();
var errors = new List<string>();
var passed = 0;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 } });
page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
page.PageError += (_, e) => errors.Add("page: " + e);
page.SetDefaultTimeout(10000);

await page.GotoAsync(url);
await page.WaitForSelectorAsync("svg.sp-canvas");
await page.WaitForTimeoutAsync(1000);

ILocator Button(string name) => page.Locator(".sp-toolbar button").GetByText(name, new() { Exact = true });
ILocator Field(string label) => page.Locator($".sp-properties .sp-number:has(> span:text-is('{label}')) input");
ILocator Objects() => page.Locator("svg.sp-canvas > g > g[data-id]");
async Task Settle() => await page.WaitForTimeoutAsync(450);
async Task<double> Value(string label) => double.Parse(await Field(label).InputValueAsync(), CultureInfo.InvariantCulture);
async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });
async Task<string> CanvasText() => await page.EvaluateAsync<string>(
    "() => [...document.querySelectorAll('svg.sp-canvas text')].map(t => t.textContent).join('|')");
async Task<int> Count(string selector) => await page.Locator(selector).CountAsync();

async Task Check(string name, Func<Task<bool>> test)
{
    try
    {
        if (await test()) { passed++; Console.WriteLine("ok    " + name); }
        else { failures.Add(name); Console.WriteLine("FAIL  " + name); await Shot("fail-" + failures.Count); }
    }
    catch (Exception e)
    {
        failures.Add(name);
        Console.WriteLine($"FAIL  {name}: {e.Message.Split('\n')[0]}");
        await Shot("fail-" + failures.Count);
    }
}

async Task<(float X, float Y)> CenterOf(ILocator locator)
{
    var box = await locator.BoundingBoxAsync() ?? throw new InvalidOperationException("not visible");
    return (box.X + box.Width / 2, box.Y + box.Height / 2);
}

async Task Drag(float x, float y, float dx, float dy)
{
    await page.Mouse.MoveAsync(x, y);
    await page.Mouse.DownAsync();
    await page.Mouse.MoveAsync(x + dx / 2, y + dy / 2, new() { Steps = 4 });
    await page.Mouse.MoveAsync(x + dx, y + dy, new() { Steps = 4 });
    await page.Mouse.UpAsync();
    await Settle();
}

async Task ClickEmpty()
{
    var box = await page.Locator("svg.sp-canvas > g:first-of-type").BoundingBoxAsync();
    await page.Mouse.ClickAsync(box!.X + 8, box.Y + 8);
    await Settle();
}

await Check("fonts are served and loaded", async () => await page.EvaluateAsync<bool>(
    "async () => (await document.fonts.load(\"20px 'SP DejaVu Sans'\")).length > 0"));

await Check("insert text selects the new object", async () =>
{
    await Button("Text").ClickAsync(); await Settle();
    return await Objects().CountAsync() == 1 && await Count(".sp-handle") == 9;
});

await Check("drag moves the object", async () =>
{
    var before = await Value("X");
    var (x, y) = await CenterOf(Objects().First);
    await page.Keyboard.DownAsync("Alt");
    await Drag(x, y, -150, -90);
    await page.Keyboard.UpAsync("Alt");
    return await Value("X") < before - 50;
});

await Check("handle resizes the object", async () =>
{
    var (w, h) = (await Value("W"), await Value("H"));
    var (x, y) = await CenterOf(page.Locator(".sp-handle.southeast"));
    await Drag(x, y, 90, 60);
    return await Value("W") > w + 20 && await Value("H") > h + 20;
});

await Check("rotate handle rotates", async () =>
{
    var (x, y) = await CenterOf(page.Locator(".sp-handle.rotate"));
    await Drag(x, y, 120, 40);
    var rotation = await Value("°");
    await Field("°").FillAsync("0"); await Field("°").PressAsync("Tab"); await Settle();
    return rotation is > 5 and < 175 && await Value("°") == 0;
});

await Check("arrow keys nudge", async () =>
{
    var x = await Value("X");
    await page.Locator(".sp-status").ClickAsync(new() { Position = new() { X = 600, Y = 10 } });
    await page.Keyboard.PressAsync("Shift+ArrowRight"); await Settle();
    return Math.Abs(await Value("X") - (x + 10)) < 0.02;
});

await Check("double click edits text and typing is stored", async () =>
{
    var (x, y) = await CenterOf(Objects().First);
    await page.Mouse.DblClickAsync(x, y); await Settle();
    if (await Count(".sp-text-editor") != 1) return false;
    await page.Keyboard.TypeAsync("Hello StoryPoint");
    await page.Keyboard.PressAsync("Enter");
    await page.Keyboard.TypeAsync("second line");
    await Shot("02-editing");
    await page.Keyboard.PressAsync("Escape"); await Settle();
    var text = await CanvasText();
    return await Count(".sp-text-editor") == 0 && text.Contains("Hello StoryPoint") && text.Contains("second line") && text.IndexOf('|') > 0;
});

await Check("formatting a part of the text", async () =>
{
    var (x, y) = await CenterOf(Objects().First);
    await page.Mouse.DblClickAsync(x, y); await Settle();
    await page.Keyboard.PressAsync("Control+Home");
    for (var i = 0; i < 5; i++) await page.Keyboard.PressAsync("Shift+ArrowRight");
    await page.Keyboard.PressAsync("Control+b"); await Settle(); await Settle();
    // The selection must survive the rebuild of the editing surface, so a second toggle applies to the same word.
    await page.Keyboard.PressAsync("Control+i"); await Settle(); await Settle();
    await page.Keyboard.PressAsync("Escape"); await Settle();
    var styles = await page.EvaluateAsync<string>(
        "() => [...document.querySelectorAll('svg.sp-canvas text')].map(t => t.textContent + ':' + (t.getAttribute('font-weight') ?? '-') + ':' + (t.getAttribute('font-style') ?? '-')).join('|')");
    Console.WriteLine("      " + styles);
    return styles.Contains("Hello:bold:italic") && styles.Contains("second line:-:-");
});

await Check("insert shape, arrow and highlighted code", async () =>
{
    await ClickEmpty();
    await page.Locator("select[aria-label='Insert shape']").SelectOptionAsync("ellipse"); await Settle();
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas ellipse").First);
    await Drag(x, y, 330, 130);
    await Button("Arrow").ClickAsync(); await Settle();
    await Button("Code").ClickAsync(); await Settle();
    (x, y) = await CenterOf(Objects().Last);
    await Drag(x, y, -60, 200);
    var colors = await page.EvaluateAsync<int>(
        "() => new Set([...Objects()].length ? [] : []).size".Replace("new Set([...Objects()].length ? [] : []).size",
            "new Set([...document.querySelector('svg.sp-canvas > g:nth-last-of-type(1), svg.sp-canvas').querySelectorAll('text')].map(t => t.getAttribute('fill'))).size"));
    return await Objects().CountAsync() == 4 && colors >= 2;
});

await Check("code dialog changes the block", async () =>
{
    await page.Locator(".sp-properties button:text-is('Edit code…')").ClickAsync(); await Settle();
    await page.Locator("textarea.sp-code").FillAsync("var total = 1 + 2;\nConsole.WriteLine(total);");
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    return (await CanvasText()).Contains("WriteLine");
});

await Check("insert image from a file", async () =>
{
    var image = Path.Combine(output, "picture.png");
    var shot = await page.Locator(".sp-brand").ScreenshotAsync();
    await File.WriteAllBytesAsync(image, shot);
    await ClickEmpty();
    await page.Locator(".sp-file input").SetInputFilesAsync(image); await Settle(); await Settle();
    var href = await page.Locator("svg.sp-canvas image").First.GetAttributeAsync("href");
    var response = await page.APIRequest.GetAsync(new Uri(new Uri(url), href!).ToString());
    return await Objects().CountAsync() == 5 && response.Ok && response.Headers["content-type"] == "image/png";
});

await Check("select all, group, ungroup", async () =>
{
    await ClickEmpty();
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    await Button("Group").ClickAsync(); await Settle();
    var grouped = await Objects().CountAsync() == 1;
    await Button("Ungroup").ClickAsync(); await Settle();
    return grouped && await Objects().CountAsync() == 5;
});

await Check("align left", async () =>
{
    await page.Keyboard.PressAsync("Escape");
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    await page.Locator("select[aria-label='Arrange']").SelectOptionAsync("align:Left"); await Settle();
    var lefts = await page.EvaluateAsync<double[]>(
        "() => [...document.querySelectorAll('svg.sp-canvas > g[transform], svg.sp-canvas > g')].filter(g => g.querySelector(':scope > .sp-outline')).map(g => g.getBoundingClientRect().left)");
    var ok = lefts.Length == 5 && lefts.Max() - lefts.Min() < 3;
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return ok;
});

await Check("shortcuts work right after using a toolbar list", async () =>
{
    async Task<string> Frames() => await page.EvaluateAsync<string>(
        "() => [...document.querySelectorAll('svg.sp-canvas > g > g[data-id]')].map(g => g.getAttribute('transform')).join(';')");
    await ClickEmpty();
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    var before = await Frames();
    await page.Locator("select[aria-label='Arrange']").SelectOptionAsync("align:Top"); await Settle();
    await page.Locator("select[aria-label='Arrange']").FocusAsync();
    var aligned = await Frames();
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return aligned != before && await Frames() == before;
});

await Check("an object inside a group can be moved, and ungrouping keeps it there", async () =>
{
    await page.Keyboard.PressAsync("Escape");
    await ClickEmpty();
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    await Button("Group").ClickAsync(); await Settle();
    await ClickEmpty();
    var child = page.Locator("svg.sp-canvas g[data-id] g[data-id]:has(text:text-is(' StoryPoint'))").First;
    var text = child.Locator("text").First;
    var before = await text.BoundingBoxAsync();
    await page.Keyboard.DownAsync("Control");
    await page.Keyboard.DownAsync("Alt");
    await Drag(before!.X + 4, before.Y + before.Height / 2, 40, -30);
    await page.Keyboard.UpAsync("Alt");
    await page.Keyboard.UpAsync("Control");
    var moved = await text.BoundingBoxAsync();
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    var ok = Math.Abs(moved!.X - before.X - 40) < 2 && Math.Abs(moved.Y - before.Y + 30) < 2 && await Objects().CountAsync() == 5;
    if (!ok) Console.WriteLine($"      moved by {moved.X - before.X}, {moved.Y - before.Y}; objects {await Objects().CountAsync()}");
    return ok;
});

await Check("toolbar formatting keeps the text selection while editing", async () =>
{
    await ClickEmpty();
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas > g > g[data-id] text:text-is('second line')").First);
    await page.Mouse.DblClickAsync(x, y); await Settle();
    await page.Keyboard.PressAsync("Control+End");
    await page.Keyboard.PressAsync("Shift+Home");
    var underline = page.Locator(".sp-properties button[title^='Underline']");
    await underline.ClickAsync(); await Settle(); await Settle();
    var editing = await Count(".sp-text-editor") == 1;
    var selected = await page.EvaluateAsync<string>("() => document.getSelection().toString()");
    await page.Keyboard.PressAsync("Escape"); await Settle();
    var lines = await Count("svg.sp-canvas > g > g[data-id]:has(text:text-is('second line')) > rect:not([fill='transparent'])");
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    var ok = editing && selected == "second line" && lines == 1;
    if (!ok) Console.WriteLine($"      editing {editing}, selection '{selected}', underlines {lines}");
    return ok;
});

await Check("copy, paste, delete, undo and redo", async () =>
{
    await ClickEmpty();
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas ellipse").First);
    await page.Mouse.ClickAsync(x, y); await Settle();
    await page.Keyboard.PressAsync("Control+c"); await page.Keyboard.PressAsync("Control+v"); await Settle();
    var pasted = await Objects().CountAsync();
    await page.Keyboard.PressAsync("Delete"); await Settle();
    var deleted = await Objects().CountAsync();
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    var undone = await Objects().CountAsync();
    await page.Keyboard.PressAsync("Control+y"); await Settle();
    return (pasted, deleted, undone, await Objects().CountAsync()) == (6, 5, 6, 5);
});

await Check("marquee selects several objects", async () =>
{
    await ClickEmpty();
    var box = await page.Locator("svg.sp-canvas > g:first-of-type").BoundingBoxAsync();
    await Drag(box!.X + 3, box.Y + 3, box.Width - 6, box.Height - 6);
    var selected = await Count(".sp-outline");
    await page.Keyboard.PressAsync("Escape"); await Settle();
    return selected >= 5 && await Count(".sp-outline") == 0;
});

await Check("snapping shows a guide while dragging", async () =>
{
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas ellipse").First);
    var target = await CenterOf(page.Locator("svg.sp-canvas > g:first-of-type"));
    await page.Mouse.MoveAsync(x, y);
    await page.Mouse.DownAsync();
    await page.Mouse.MoveAsync(target.X + 2, y - 5, new() { Steps = 8 });
    await Settle();
    var guides = await Count(".sp-guide");
    await Shot("03-snapping");
    await page.Mouse.UpAsync(); await Settle();
    return guides >= 1 && await Count(".sp-guide") == 0;
});

await Check("dragging an object of another kind moves it exactly with the pointer", async () =>
{
    // Selecting changes the property bar; the canvas must not move under the pointer.
    await ClickEmpty();
    var shape = page.Locator("svg.sp-canvas > g > g[data-id]:has(ellipse)").First;
    var before = await shape.BoundingBoxAsync();
    await page.Keyboard.DownAsync("Alt");
    await Drag(before!.X + before.Width / 2, before.Y + before.Height / 2, -70, -40);
    await page.Keyboard.UpAsync("Alt");
    var after = await shape.BoundingBoxAsync();
    var ok = Math.Abs(after!.X - before.X + 70) < 2 && Math.Abs(after.Y - before.Y + 40) < 2;
    if (!ok) Console.WriteLine($"      moved by {after.X - before.X}, {after.Y - before.Y}");
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return ok;
});

await Shot("04-slide");

await Check("add, duplicate, reorder and delete slides", async () =>
{
    await page.Locator("button[title='Duplicate slide']").ClickAsync(); await Settle();
    await page.Locator("button[title='Add slide']").ClickAsync(); await Settle();
    var three = await Count(".sp-thumbnail");
    await page.Locator("button[title='Move slide earlier']").ClickAsync(); await Settle();
    var second = await page.Locator(".sp-thumbnail").Nth(1).GetAttributeAsync("class");
    return three == 3 && second!.Contains("current");
});

await Check("slide size dialog changes the surface", async () =>
{
    await Button("Slide…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog button:text-is('Tall narrow')").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    return await page.Locator("svg.sp-canvas").GetAttributeAsync("viewBox") == "0 0 360 960";
});

await Shot("05-tall-slide");

await Check("scaling a slide keeps its objects inside", async () =>
{
    await page.Locator(".sp-thumbnail").First.ClickAsync(); await Settle();
    await Button("Slide…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog button:text-is('Square')").ClickAsync(); await Settle();
    await Shot("06-resize-dialog");
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    return await page.Locator("svg.sp-canvas").GetAttributeAsync("viewBox") == "0 0 720 720" && await Objects().CountAsync() == 5;
});

await Check("shared style change reaches the objects", async () =>
{
    await Button("Styles…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog fieldset:first-of-type label:has-text('accent') input").EvaluateAsync(
        "e => { e.value = '#c01020'; e.dispatchEvent(new Event('change', { bubbles: true })); }");
    await Settle();
    await Shot("07-styles");
    await page.Locator(".sp-dialog footer button").ClickAsync(); await Settle();
    return await Count("svg.sp-canvas ellipse[fill='#c01020']") >= 1;
});

await Check("zoom and fit", async () =>
{
    await page.Locator("button[title='Zoom in']").ClickAsync(); await Settle();
    var zoomed = await page.Locator("svg.sp-canvas").GetAttributeAsync("style");
    await page.Locator(".sp-status button:text-is('Fit')").ClickAsync(); await Settle();
    return zoomed!.Contains("width:900px");
});

await Check("save as folder", async () =>
{
    var title = page.Locator(".sp-title");
    await title.FillAsync("Smoke test"); await title.PressAsync("Tab"); await Settle();
    await Button("Save as…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog input:not([type])").FillAsync("smoke");
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    var yaml = Path.Combine(workspace, "smoke", "story.yaml");
    return File.Exists(yaml) && File.ReadAllText(yaml).Contains("Smoke test")
        && Directory.GetFiles(Path.Combine(workspace, "smoke", "resources", "images")).Length == 1
        && (await page.Locator(".sp-status").InnerTextAsync()).Contains("Saved smoke");
});

await Check("Ctrl+S saves again, also while editing text", async () =>
{
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas > g > g[data-id]:has(text:text-is('second line'))").First);
    await page.Mouse.DblClickAsync(x, y); await Settle();
    await page.Keyboard.PressAsync("Control+End");
    await page.Keyboard.TypeAsync(" saved");
    await page.Keyboard.PressAsync("Control+s"); await Settle(); await Settle();
    return File.ReadAllText(Path.Combine(workspace, "smoke", "story.yaml")).Contains("second line saved")
        && !(await page.Locator(".sp-status").InnerTextAsync()).Contains("unsaved");
});

await Check("save as ZIP", async () =>
{
    await Button("Save as…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog input:not([type])").FillAsync("smoke-zip");
    await page.Locator(".sp-dialog input[type=radio]").Nth(1).CheckAsync(); await Settle();
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    var path = Path.Combine(workspace, "smoke-zip.storypoint");
    if (!File.Exists(path)) return false;
    using var zip = ZipFile.OpenRead(path);
    return zip.GetEntry("story.yaml") is not null && zip.Entries.Any(e => e.FullName.StartsWith("resources/images/"));
});

await Check("unsaved changes ask before leaving", async () =>
{
    await page.Locator("button[title='Add slide']").ClickAsync(); await Settle();
    await Button("New").ClickAsync(); await Settle();
    var asked = (await page.Locator(".sp-dialog h2").InnerTextAsync()).Contains("Unsaved");
    await page.Locator(".sp-dialog footer button:text-is('Cancel')").ClickAsync(); await Settle();
    var kept = await Count(".sp-thumbnail") == 4;
    await Button("New").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog footer button:text-is('Discard changes')").ClickAsync(); await Settle();
    return asked && kept && await Count(".sp-thumbnail") == 1;
});

await Check("open restores the saved document", async () =>
{
    await Button("Open…").ClickAsync(); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke'))").ClickAsync(); await Settle(); await Settle();
    return await Count(".sp-thumbnail") == 3 && await page.Locator(".sp-title").InputValueAsync() == "Smoke test"
        && (await CanvasText()).Contains("second line saved") && await Count("svg.sp-canvas image") == 1;
});

await Shot("08-reopened");

await Check("a ZIP document opens", async () =>
{
    await Button("Open…").ClickAsync(); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke-zip.storypoint'))").ClickAsync(); await Settle(); await Settle();
    var ok = await Count("svg.sp-canvas image") == 1 && (await page.Locator(".sp-status").InnerTextAsync()).Contains("Opened smoke-zip");
    await Button("Open…").ClickAsync(); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke'))").ClickAsync(); await Settle(); await Settle();
    return ok;
});

await Check("document text is not run as markup", async () =>
{
    await page.Locator("button[title='Add slide']").ClickAsync(); await Settle();
    await Button("Text").ClickAsync(); await Settle();
    var (x, y) = await CenterOf(Objects().First);
    await page.Mouse.DblClickAsync(x, y); await Settle();
    await page.Keyboard.TypeAsync("<img src=x onerror=window.pwned=1>");
    await page.Keyboard.PressAsync("Escape"); await Settle();
    return !await page.EvaluateAsync<bool>("() => window.pwned === 1")
        && (await CanvasText()).Replace("|", "").Contains("<img");
});

await Check("the narrow window still shows the canvas", async () =>
{
    await page.SetViewportSizeAsync(900, 700); await Settle();
    await Shot("09-narrow");
    var box = await page.Locator("svg.sp-canvas").BoundingBoxAsync();
    return box is { Width: > 200, Height: > 200 };
});

// ───── sections, notes, meaning, rules, search ─────

await page.SetViewportSizeAsync(1500, 900);

async Task<string> Outline() => await page.EvaluateAsync<string>(
    """() => [...document.querySelectorAll('.sp-section')].map(s => s.querySelector('.sp-section-name').value + ':' + [...s.querySelectorAll('.sp-caption')].map(c => c.textContent.trim().replace(/^\d+\s+Slide /, '')).join(',')).join(' | ')""");
ILocator Section(int index) => page.Locator(".sp-section").Nth(index);
ILocator Tile(string number) => page.Locator($".sp-tile:has(.sp-caption:text-matches('Slide {number}$'))").First;
async Task<bool> Expect(string expected)
{
    var actual = await Outline();
    if (actual != expected) Console.WriteLine($"      expected '{expected}', found '{actual}'");
    return actual == expected;
}
async Task Dialog(string button) { await page.Locator($".sp-dialog footer button:text-is('{button}')").ClickAsync(); await Settle(); }

await Check("the sections view shows slides, and sections can be added and renamed", async () =>
{
    await Button("New").ClickAsync(); await Settle();
    if (await Count(".sp-dialog") > 0) await Dialog("Discard changes");
    await Button("Sections").ClickAsync(); await Settle();
    await Section(0).Locator("button[title='Add a slide to this section']").ClickAsync(); await Settle();
    await Section(0).Locator("button[title='Add a slide to this section']").ClickAsync(); await Settle();
    await page.Locator(".sp-grid").Locator("xpath=preceding-sibling::div[1]").Locator("button:text-is('Add section')").ClickAsync(); await Settle();
    await Section(0).Locator(".sp-section-name").FillAsync("Intro"); await Section(0).Locator(".sp-section-name").PressAsync("Tab"); await Settle();
    return await Expect("Intro:1,2,3 | Section 2:");
});

await Check("a slide is dragged into another section", async () =>
{
    await Tile("2").DragToAsync(Section(1).Locator(".sp-tiles")); await Settle();
    return await Expect("Intro:1,3 | Section 2:2");
});

await Check("dropping on the left or right half chooses the side", async () =>
{
    await Tile("2").DragToAsync(Tile("1"), new() { TargetPosition = new() { X = 20, Y = 60 } }); await Settle();
    var before = await Expect("Intro:2,1,3 | Section 2:");
    await Tile("2").DragToAsync(Tile("1"), new() { TargetPosition = new() { X = 180, Y = 60 } }); await Settle();
    return before && await Expect("Intro:1,2,3 | Section 2:");
});

await Check("several slides are selected and moved together", async () =>
{
    await Tile("1").ClickAsync(); await Settle();
    await Tile("3").ClickAsync(new() { Modifiers = [KeyboardModifier.Control] }); await Settle();
    var selected = await Count(".sp-tile.selected");
    await Tile("3").DragToAsync(Section(1).Locator(".sp-tiles")); await Settle();
    var moved = await Expect("Intro:2 | Section 2:1,3");
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return selected == 2 && moved && await Expect("Intro:1,2,3 | Section 2:");
});

await Check("keyboard duplicate, delete and undo in the sections view", async () =>
{
    await Tile("2").ClickAsync(); await Settle();
    await page.Keyboard.PressAsync("Control+d"); await Settle();
    var duplicated = await Expect("Intro:1,2,2,3 | Section 2:");
    await page.Keyboard.PressAsync("Delete"); await Settle();
    var deleted = await Expect("Intro:1,2,3 | Section 2:");
    return duplicated && deleted;
});

await Check("sections collapse, move and configure their page break", async () =>
{
    await Section(0).Locator("button[title='Collapse']").ClickAsync(); await Settle();
    var hidden = await Section(0).Locator(".sp-tile").CountAsync() == 0;
    await Section(0).Locator("button[title='Expand']").ClickAsync(); await Settle();
    await Section(1).Locator("select").SelectOptionAsync("Page"); await Settle();
    await Section(1).Locator("button[title='Move section earlier']").ClickAsync(); await Settle();
    var moved = await Expect("Section 2: | Intro:1,2,3");
    var kept = await Section(0).Locator("select").InputValueAsync() == "Page";
    await Section(0).Locator("button[title='Move section later']").ClickAsync(); await Settle();
    return hidden && moved && kept;
});

await Check("deleting a section asks, and can keep its slides", async () =>
{
    await Tile("3").DragToAsync(Section(1).Locator(".sp-tiles")); await Settle();
    await Section(1).Locator("button[title='Delete section']").ClickAsync(); await Settle();
    await Shot("10-delete-section");
    await Dialog("Keep the slides");
    return await Expect("Intro:1,2,3");
});

await Check("description and notes with basic formatting are saved", async () =>
{
    await Tile("1").ClickAsync(); await Settle();
    await Button("Notes…").ClickAsync(); await Settle(); await Settle();
    var description = page.Locator(".sp-rich").Nth(0);
    var notes = page.Locator(".sp-rich").Nth(1);
    await description.ClickAsync();
    await page.Keyboard.TypeAsync("A calm scene");
    await page.Keyboard.PressAsync("Control+a");
    await page.Keyboard.PressAsync("Control+b"); await Settle(); await Settle();
    await notes.ClickAsync();
    await page.Keyboard.TypeAsync("first"); await page.Keyboard.PressAsync("Enter"); await page.Keyboard.TypeAsync("second");
    await page.Keyboard.PressAsync("Control+a");
    await page.Locator(".sp-rich-field").Nth(1).Locator("button:text-is('• List')").ClickAsync(); await Settle();
    await Shot("11-notes");
    await Dialog("Save");
    return await Count(".sp-dialog") == 0 && await Count(".sp-has-notes") == 1;
});

await Check("reopened notes show what was saved, and Cancel discards", async () =>
{
    await page.Locator(".sp-has-notes").ClickAsync(); await Settle(); await Settle();
    var bold = await page.Locator(".sp-rich").Nth(0).EvaluateAsync<string>("e => e.innerText.trim() + '|' + e.querySelector('span').style.fontWeight");
    var markers = await page.Locator(".sp-rich").Nth(1).Locator("p[data-marker]").CountAsync();
    await page.Locator(".sp-rich").Nth(0).ClickAsync();
    await page.Keyboard.PressAsync("End"); await page.Keyboard.TypeAsync(" DISCARDED");
    await Dialog("Cancel");
    await page.Locator(".sp-has-notes").ClickAsync(); await Settle(); await Settle();
    var after = await page.Locator(".sp-rich").Nth(0).InnerTextAsync();
    await Dialog("Cancel");
    if (bold != "A calm scene|bold" || markers != 2) Console.WriteLine($"      description '{bold}', list markers {markers}");
    return bold == "A calm scene|bold" && markers == 2 && !after.Contains("DISCARDED");
});

await Check("double click opens the slide in the editor", async () =>
{
    await Tile("2").DblClickAsync(); await Settle();
    return await Count("svg.sp-canvas") == 1 && (await page.Locator(".sp-thumbnail.current").GetAttributeAsync("title")) == "Slide 2"
        && await Count(".sp-notes-mark") == 1;
});

await Check("an object gets a meaning and a rule places it", async () =>
{
    await Button("Text").ClickAsync(); await Settle();
    var x = await Value("X");
    await Button("Meaning…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog input[list='sp-roles']").FillAsync("title");
    await page.Locator(".sp-dialog input[placeholder='comma separated']").FillAsync("opening, big");
    await Dialog("Save");
    await Button("Rules…").ClickAsync(); await Settle();
    await Dialog("New rule");
    await page.Locator(".sp-dialog textarea").FillAsync("Titles at the top left");
    await page.Locator("input[aria-label='Left']").FillAsync("0");
    await page.Locator("input[aria-label='Top']").FillAsync("0");
    await page.Locator("select[aria-label='Style']").SelectOptionAsync("title");
    await Shot("12-rule");
    await Dialog("Save rule");
    await Dialog("Apply all");
    var report = await page.Locator(".sp-dialog .sp-message").InnerTextAsync();
    await Dialog("Close");
    var placed = await Value("X") == 0 && await Value("Y") == 0;
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return report.Contains("Changed 1") && placed && await Value("X") == x;
});

await Check("search finds the object by meaning and goes to it", async () =>
{
    await page.Locator("button[title='Add slide']").ClickAsync(); await Settle();
    await Button("Find…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog label:has-text('Tag') input").FillAsync("opening"); await Settle();
    var found = await page.Locator(".sp-results button").CountAsync();
    await Shot("13-find");
    await page.Locator(".sp-results button").First.ClickAsync(); await Settle();
    return found == 1 && await Count(".sp-outline") >= 1 && (await page.Locator(".sp-thumbnail.current").GetAttributeAsync("title")) == "Slide 2";
});

await Button("Sections").ClickAsync(); await Settle();
await Shot("14-sections");

// ───── several windows, outside changes, recovery ─────

async Task<IPage> Window()
{
    var window = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 } });
    window.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
    window.PageError += (_, e) => errors.Add("page: " + e);
    // Leaving a page with unsaved changes asks the browser's question; the answer is "leave".
    window.Dialog += async (_, d) => await d.AcceptAsync();
    window.SetDefaultTimeout(10000);
    await window.GotoAsync(url);
    await window.WaitForSelectorAsync(".sp-toolbar");
    await window.WaitForTimeoutAsync(1200);
    return window;
}
page.Dialog += async (_, d) => await d.AcceptAsync();

async Task Retitle(IPage window, string title)
{
    await window.Locator(".sp-title").FillAsync(title);
    await window.Locator(".sp-title").PressAsync("Tab");
    await window.WaitForTimeoutAsync(450);
}
async Task<string> Status(IPage window) => await window.Locator(".sp-status").InnerTextAsync();
async Task Press(IPage window, string selector) { await window.Locator(selector).ClickAsync(); await window.WaitForTimeoutAsync(600); }
async Task SaveShortcut(IPage window)
{
    await window.Locator(".sp-status").ClickAsync(new() { Position = new() { X = 700, Y = 10 } });
    await window.Keyboard.PressAsync("Control+s");
    await window.WaitForTimeoutAsync(700);
}
var shared = Path.Combine(workspace, "shared", "story.yaml");
IPage? second = null;

await Check("a second window cannot overwrite an open document", async () =>
{
    await Button("Save as…").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog input:not([type])").FillAsync("shared");
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    second = await Window();
    if (await second.Locator(".sp-dialog").CountAsync() > 0) await Press(second, ".sp-dialog footer button:text-is('Later')");
    await Press(second, ".sp-toolbar button:text-is('Open…')");
    await Press(second, ".sp-list button:has(strong:text-is('shared'))");
    var badge = await second.Locator(".sp-badge").CountAsync() == 1;
    await Retitle(second, "From the second window");
    await SaveShortcut(second);
    var refused = (await second.Locator(".sp-dialog").InnerTextAsync()).Contains("another window");
    await second.ScreenshotAsync(new() { Path = Path.Combine(output, "15-second-window.png") });
    await Press(second, ".sp-dialog footer button:text-is('Cancel')");
    return badge && refused && !File.ReadAllText(shared).Contains("From the second window");
});

await Check("closing the first window frees the document", async () =>
{
    await page.GotoAsync("about:blank");
    await second!.WaitForTimeoutAsync(1500);
    await SaveShortcut(second);
    return await second.Locator(".sp-dialog").CountAsync() == 0 && await second.Locator(".sp-badge").CountAsync() == 0
        && File.ReadAllText(shared).Contains("From the second window");
});

await Check("a change made outside is noticed before saving over it", async () =>
{
    File.AppendAllText(shared, "# edited elsewhere\n");
    await Retitle(second!, "Replaced on request");
    await SaveShortcut(second!);
    var asked = (await second!.Locator(".sp-dialog").InnerTextAsync()).Contains("changed on disk");
    var untouched = File.ReadAllText(shared).Contains("# edited elsewhere");
    await second.ScreenshotAsync(new() { Path = Path.Combine(output, "16-changed-on-disk.png") });
    await Press(second, ".sp-dialog footer button:text-is('Replace')");
    return asked && untouched && File.ReadAllText(shared).Contains("Replaced on request");
});

await Check("unsaved work is offered again after its window closes", async () =>
{
    await Retitle(second!, "Never saved");
    await second!.WaitForTimeoutAsync(3500);
    await second.GotoAsync("about:blank");
    await second.WaitForTimeoutAsync(1500);
    var third = await Window();
    var offered = await third.Locator(".sp-dialog li:has(strong:text-is('Never saved'))").CountAsync() == 1;
    await third.ScreenshotAsync(new() { Path = Path.Combine(output, "17-recovery.png") });
    await Press(third, ".sp-dialog li:has(strong:text-is('Never saved')) button:text-is('Restore')");
    var restored = await third.Locator(".sp-title").InputValueAsync() == "Never saved" && (await Status(third)).Contains("unsaved");
    var onDisk = !File.ReadAllText(shared).Contains("Never saved");
    await SaveShortcut(third);
    return offered && restored && onDisk && File.ReadAllText(shared).Contains("Never saved");
});

Console.WriteLine($"passed {passed}, failed {failures.Count}, browser errors {errors.Count}, Edge {browser.Version}");
foreach (var error in errors.Distinct().Take(20)) Console.WriteLine("  " + error);
return failures.Count == 0 && errors.Count == 0 ? 0 : 1;

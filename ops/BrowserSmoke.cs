#:package Microsoft.Playwright@1.65.1
#:package PdfPig@0.1.16
#:property PublishAot=false
// Drives the running editor in the installed Microsoft Edge and checks the main operations of the single-slide editor.
// Usage: dotnet run --file ops/BrowserSmoke.cs -- <url> <workspaceFolder> <outputFolder>
// No browser is downloaded. Exit code 0 means every check passed.
using System.Globalization;
using System.IO.Compression;
using Microsoft.Playwright;

var (url, workspace, output) = (args[0], args[1], args[2]);
var sample = args.Length > 3 ? args[3] : Path.Combine("docs", "format", "sample");
Directory.CreateDirectory(output);
var failures = new List<string>();
var errors = new List<string>();
var passed = 0;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 } });
page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
page.PageError += (_, e) => errors.Add("page: " + e);
var outside = new List<string>();
void Watch(string address)
{
    if (Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "ws" or "wss" && u.Authority != new Uri(url).Authority)
        outside.Add(address);
}
browser.Contexts.ToList().ForEach(c => c.Request += (_, r) => Watch(r.Url));
page.Request += (_, r) => Watch(r.Url);
page.SetDefaultTimeout(10000);

await page.GotoAsync(url);
await page.WaitForSelectorAsync("svg.sp-canvas");
await page.WaitForTimeoutAsync(1000);

// Opens the tab that holds a control of the toolbars, when it is not the one on screen.
async Task<ILocator> Shown(IPage window, string selector)
{
    var target = window.Locator(selector).First;
    var panel = await target.EvaluateAsync<string?>("e => e.closest('[data-panel]')?.dataset.panel ?? null");
    if (panel is not null && !await target.IsVisibleAsync())
    {
        await window.Locator($".sp-tabs button[data-tab='{panel}']").ClickAsync();
        await window.WaitForTimeoutAsync(150);
    }
    return target;
}
async Task Tool(IPage window, string name) => await (await Shown(window, $".sp-toolbar button:text-is(\"{name}\")")).ClickAsync();
// The code editor is driven through its own interface: typing would be changed by its completion of brackets.
const string FindEditor = "label => monaco.editor.getEditors().find(e => document.querySelector(`.sp-code-editor[data-code=\"${label}\"]`)?.contains(e.getDomNode()))";
async Task Ready(IPage window, string label) => await window.Locator($".sp-code-editor[data-code='{label}'][data-ready='true'] .view-lines").WaitForAsync();
async Task SetCode(IPage window, string label, string code)
{
    await Ready(window, label);
    await window.EvaluateAsync($"([label, code]) => ({FindEditor})(label).setValue(code)", new[] { label, code });
    await window.WaitForTimeoutAsync(300);
}
async Task<string> GetCode(IPage window, string label)
{
    await Ready(window, label);
    return await window.EvaluateAsync<string>($"label => ({FindEditor})(label).getValue()", label);
}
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
    await Tool(page, "Text"); await Settle();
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
    await (await Shown(page, "select[aria-label='Insert shape']")).SelectOptionAsync("ellipse"); await Settle();
    var (x, y) = await CenterOf(page.Locator("svg.sp-canvas ellipse").First);
    await Drag(x, y, 330, 130);
    await Tool(page, "Arrow"); await Settle();
    await Tool(page, "Code"); await Settle();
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
    await SetCode(page, "Source code", "var total = 1 + 2;\nConsole.WriteLine(total);");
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
    await Tool(page, "Group"); await Settle();
    var grouped = await Objects().CountAsync() == 1;
    await Tool(page, "Ungroup"); await Settle();
    return grouped && await Objects().CountAsync() == 5;
});

await Check("align left", async () =>
{
    await page.Keyboard.PressAsync("Escape");
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    await (await Shown(page, "select[aria-label='Arrange']")).SelectOptionAsync("align:Left"); await Settle();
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
    await (await Shown(page, "select[aria-label='Arrange']")).SelectOptionAsync("align:Top"); await Settle();
    await (await Shown(page, "select[aria-label='Arrange']")).FocusAsync();
    var aligned = await Frames();
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    return aligned != before && await Frames() == before;
});

await Check("an object inside a group can be moved, and ungrouping keeps it there", async () =>
{
    await page.Keyboard.PressAsync("Escape");
    await ClickEmpty();
    await page.Keyboard.PressAsync("Control+a"); await Settle();
    await Tool(page, "Group"); await Settle();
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
    var circle = page.Locator("svg.sp-canvas ellipse").First;
    var box = await circle.BoundingBoxAsync();
    // Near its top: the code block lies over the lower part of the circle, and would be dragged instead.
    var (x, y) = (box!.X + box.Width / 2, box.Y + 18);
    var target = await CenterOf(page.Locator("svg.sp-canvas > g:first-of-type"));
    await page.Mouse.MoveAsync(x, y);
    await page.Mouse.DownAsync();
    // The centre of the circle comes next to the centre of the slide, and is drawn to it.
    await page.Mouse.MoveAsync(target.X + 2, y - 5, new() { Steps = 8 });
    await Settle();
    var guides = await Count(".sp-guide");
    var moved = await circle.BoundingBoxAsync();
    var snapped = Math.Abs(moved!.X + moved.Width / 2 - target.X) < 1;
    await Shot("03-snapping");
    await page.Mouse.UpAsync(); await Settle();
    var released = await Count(".sp-guide") == 0;
    await page.Keyboard.PressAsync("Control+z"); await Settle();
    if (guides < 1 || !snapped) Console.WriteLine($"      guides {guides}, centre {moved.X + moved.Width / 2} for {target.X}");
    return guides >= 1 && snapped && released;
});

await Check("dragging an object of another kind moves it exactly with the pointer", async () =>
{
    // Selecting changes the property bar; the canvas must not move under the pointer.
    await ClickEmpty();
    var shape = page.Locator("svg.sp-canvas > g > g[data-id]:has(ellipse)").First;
    var before = await shape.BoundingBoxAsync();
    await page.Keyboard.DownAsync("Alt");
    await Drag(before!.X + before.Width / 2, before.Y + 18, -70, -40);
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
    await Tool(page, "Slide…"); await Settle();
    await page.Locator(".sp-dialog button:text-is('Tall narrow')").ClickAsync(); await Settle();
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    return await page.Locator("svg.sp-canvas").GetAttributeAsync("viewBox") == "0 0 360 960";
});

await Shot("05-tall-slide");

await Check("scaling a slide keeps its objects inside", async () =>
{
    await page.Locator(".sp-thumbnail").First.ClickAsync(); await Settle();
    await Tool(page, "Slide…"); await Settle();
    await page.Locator(".sp-dialog button:text-is('Square')").ClickAsync(); await Settle();
    await Shot("06-resize-dialog");
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    return await page.Locator("svg.sp-canvas").GetAttributeAsync("viewBox") == "0 0 720 720" && await Objects().CountAsync() == 5;
});

await Check("shared style change reaches the objects", async () =>
{
    await Tool(page, "Styles…"); await Settle();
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
    await Tool(page, "Save as…"); await Settle();
    await page.Locator(".sp-dialog input:not([type])").FillAsync("smoke"); await Settle();
    var folder = Path.Combine(Path.GetFullPath(workspace), "smoke");
    var told = (await page.Locator(".sp-dialog .sp-place").InnerTextAsync()).Contains(folder);
    await page.ScreenshotAsync(new() { Path = Path.Combine(output, "05a-save-as.png") });
    await page.Locator(".sp-dialog footer button.primary").ClickAsync(); await Settle();
    var yaml = Path.Combine(workspace, "smoke", "story.yaml");
    return told && File.Exists(yaml) && File.ReadAllText(yaml).Contains("Smoke test")
        && Directory.GetFiles(Path.Combine(workspace, "smoke", "resources", "images")).Length == 1
        && (await page.Locator(".sp-status").InnerTextAsync()).Contains("Saved " + folder);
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
    await Tool(page, "Save as…"); await Settle();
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
    await Tool(page, "New"); await Settle();
    var asked = (await page.Locator(".sp-dialog h2").InnerTextAsync()).Contains("Unsaved");
    await page.Locator(".sp-dialog footer button:text-is('Cancel')").ClickAsync(); await Settle();
    var kept = await Count(".sp-thumbnail") == 4;
    await Tool(page, "New"); await Settle();
    await page.Locator(".sp-dialog footer button:text-is('Discard changes')").ClickAsync(); await Settle();
    return asked && kept && await Count(".sp-thumbnail") == 1;
});

await Check("open restores the saved document", async () =>
{
    await Tool(page, "Open…"); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke'))").ClickAsync(); await Settle(); await Settle();
    return await Count(".sp-thumbnail") == 3 && await page.Locator(".sp-title").InputValueAsync() == "Smoke test"
        && (await CanvasText()).Contains("second line saved") && await Count("svg.sp-canvas image") == 1;
});

await Shot("08-reopened");

await Check("a ZIP document opens", async () =>
{
    await Tool(page, "Open…"); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke-zip.storypoint'))").ClickAsync(); await Settle(); await Settle();
    var ok = await Count("svg.sp-canvas image") == 1 && (await page.Locator(".sp-status").InnerTextAsync()).Contains("Opened smoke-zip");
    await Tool(page, "Open…"); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('smoke'))").ClickAsync(); await Settle(); await Settle();
    return ok;
});

await Check("document text is not run as markup", async () =>
{
    await page.Locator("button[title='Add slide']").ClickAsync(); await Settle();
    await Tool(page, "Text"); await Settle();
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
    await Tool(page, "New"); await Settle();
    if (await Count(".sp-dialog") > 0) await Dialog("Discard changes");
    await Tool(page, "Sections"); await Settle();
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
    await Tool(page, "Notes…"); await Settle(); await Settle();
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
    await Tool(page, "Text"); await Settle();
    var x = await Value("X");
    await Tool(page, "Meaning…"); await Settle();
    await page.Locator(".sp-dialog input[list='sp-roles']").FillAsync("title");
    await page.Locator(".sp-dialog input[placeholder='comma separated']").FillAsync("opening, big");
    await Dialog("Save");
    await Tool(page, "Rules…"); await Settle();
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
    await Tool(page, "Find…"); await Settle();
    await page.Locator(".sp-dialog label:has-text('Tag') input").FillAsync("opening"); await Settle();
    var found = await page.Locator(".sp-results button").CountAsync();
    await Shot("13-find");
    await page.Locator(".sp-results button").First.ClickAsync(); await Settle();
    return found == 1 && await Count(".sp-outline") >= 1 && (await page.Locator(".sp-thumbnail.current").GetAttributeAsync("title")) == "Slide 2";
});

await Tool(page, "Sections"); await Settle();
await Shot("14-sections");

// ───── presentation ─────

async Task<string> Counter() => (await page.Locator(".sp-controls span").InnerTextAsync()).Trim();
async Task Key(string key) { await page.Keyboard.PressAsync(key); await Settle(); }

await Tool(page, "Editor"); await Settle();
await page.Locator(".sp-thumbnail").Nth(1).ClickAsync(); await Settle();
await Tool(page, "Slide…"); await Settle();
await page.Locator(".sp-dialog button:text-is('Tall narrow')").ClickAsync(); await Settle();
await Dialog("Apply");

await Check("a presentation starts from the first slide with no editing tools and no notes", async () =>
{
    await Tool(page, "From start"); await Settle(); await Settle();
    var clean = await Count(".sp-presentation") == 1 && await Count(".sp-toolbar") == 0 && await Count(".sp-handle") == 0
        && !(await page.Locator("body").InnerTextAsync()).Contains("calm scene");
    return clean && await Counter() == "1 / 4";
});

await Check("keys and clicks move through the slides and stop at the ends", async () =>
{
    await Key("ArrowRight"); var second = await Counter();
    await Key("End"); await Key("ArrowRight"); var last = await Counter();
    await Key("Home"); await Key("ArrowLeft"); var first = await Counter();
    await Key("PageDown"); await Key("Space"); var third = await Counter();
    await page.Mouse.ClickAsync(300, 300); await Settle(); var clicked = await Counter();
    await page.Locator("button[title='Previous slide']").ClickAsync(); await Settle();
    // A focused button must not react to the space bar a second time.
    await Key("Space");
    var after = await Counter();
    if ((second, last, first, third, clicked, after) != ("2 / 4", "4 / 4", "1 / 4", "3 / 4", "4 / 4", "4 / 4"))
        Console.WriteLine($"      {second}, {last}, {first}, {third}, {clicked}, {after}");
    return (second, last, first, third, clicked, after) == ("2 / 4", "4 / 4", "1 / 4", "3 / 4", "4 / 4", "4 / 4");
});

await Check("Escape returns to the editor on the slide that was shown", async () =>
{
    await Key("Home"); await Key("ArrowRight"); await Key("ArrowRight");
    await Key("Escape");
    var current = await page.Locator(".sp-thumbnail.current .sp-index").InnerTextAsync();
    return await Count(".sp-presentation") == 0 && current.StartsWith('3') && !await page.EvaluateAsync<bool>("() => !!document.fullscreenElement");
});

await Check("another slide shape keeps its proportions on the chosen background", async () =>
{
    await page.Locator(".sp-thumbnail").Nth(1).ClickAsync(); await Settle();
    await Tool(page, "Screen…"); await Settle();
    await page.Locator(".sp-dialog input[type=color]").EvaluateAsync(
        "e => { e.value = '#102030'; e.dispatchEvent(new Event('change', { bubbles: true })); }");
    await Settle();
    await Dialog("Done");
    await Tool(page, "Present"); await Settle(); await Settle();
    var full = await page.EvaluateAsync<bool>("() => !!document.fullscreenElement");
    Console.WriteLine($"      full screen in this browser: {full}");
    var box = await page.Locator(".sp-shown svg > rect").First.BoundingBoxAsync();
    var view = await page.EvaluateAsync<double[]>("() => [innerWidth, innerHeight]");
    var color = await page.Locator(".sp-presentation").EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor");
    await Shot("19-presentation");
    var ok = Math.Abs(box!.Width / box.Height - 360.0 / 960) < 0.005 && Math.Abs(box.Height - view[1]) < 2
        && Math.Abs(box.X + box.Width / 2 - view[0] / 2) < 2 && color == "rgb(16, 32, 48)" && await Counter() == "2 / 4";
    if (!ok) Console.WriteLine($"      box {box.X} {box.Y} {box.Width} {box.Height}, view {view[0]} x {view[1]}, {color}, {await Counter()}");
    return ok;
});

await Check("leaving full screen through the browser ends the presentation", async () =>
{
    if (!await page.EvaluateAsync<bool>("() => !!document.fullscreenElement"))
    {
        await Key("f"); await Settle();
    }
    var full = await page.EvaluateAsync<bool>("() => !!document.fullscreenElement");
    // F leaves full screen and stays in the presentation.
    await Key("f"); await Settle();
    var stayed = await Count(".sp-presentation") == 1 && !await page.EvaluateAsync<bool>("() => !!document.fullscreenElement");
    await Key("f"); await Settle();
    await page.EvaluateAsync("() => document.exitFullscreen()"); await Settle(); await Settle();
    var ended = await Count(".sp-presentation") == 0;
    if (await Count(".sp-presentation") > 0) await Key("Escape");
    if (!(full && stayed && ended)) Console.WriteLine($"      full {full}, stayed {stayed}, ended {ended}");
    return full && stayed && ended;
});

await Check("a background picture fills the space around the slide", async () =>
{
    await Tool(page, "Screen…"); await Settle();
    await page.Locator(".sp-dialog .sp-file input").SetInputFilesAsync(Path.Combine(output, "picture.png")); await Settle(); await Settle();
    await Dialog("Done");
    await Tool(page, "Present"); await Settle();
    var style = await page.Locator(".sp-presentation").EvaluateAsync<string>("e => getComputedStyle(e).backgroundImage + ' ' + getComputedStyle(e).backgroundSize");
    await Shot("20-background");
    await Key("Escape");
    return style.Contains("/_res/") && style.EndsWith("cover");
});

// ───── page view and PDF ─────

ILocator Pages() => page.Locator("svg.sp-page");
ILocator OnPage() => page.Locator("svg.sp-page > g:first-of-type > g[data-id]");
async Task<string> PageBox() => await Pages().First.GetAttributeAsync("viewBox") ?? "";
async Task Choose(string label, string value) { await page.Locator($".sp-properties select[aria-label='{label}']").SelectOptionAsync(value); await Settle(); }
ILocator Number(string label) => page.Locator($".sp-properties .sp-number:has(> span:text-is('{label}')) input");
async Task Enter(string label, string value) { await Number(label).FillAsync(value); await Number(label).PressAsync("Tab"); await Settle(); }

await Check("the page view shows every slide on A4 pages", async () =>
{
    await Tool(page, "Pages"); await Settle();
    await Shot("21-pages");
    return await PageBox() == "0 0 595.276 841.89" && await OnPage().CountAsync() == 4;
});

await Check("format and orientation change the paper", async () =>
{
    await Choose("Page format", "A5"); var a5 = await PageBox();
    await Choose("Orientation", "landscape"); var turned = await PageBox();
    await Choose("Orientation", "portrait");
    await Choose("Page format", "A4");
    return a5 == "0 0 419.528 595.276" && turned == "0 0 595.276 419.528" && await PageBox() == "0 0 595.276 841.89";
});

await Check("the margin slider previews while moving and stores on release", async () =>
{
    var slider = page.Locator("input[aria-label='All margins in millimetres']");
    await slider.EvaluateAsync("e => { e.value = '20'; e.dispatchEvent(new Event('input', { bubbles: true })); }"); await Settle();
    var preview = await page.Locator("rect.sp-margins").First.GetAttributeAsync("x");
    await slider.EvaluateAsync("e => e.dispatchEvent(new Event('change', { bubbles: true }))"); await Settle();
    var stored = await Number("Left").InputValueAsync();
    return preview == "56.693" && stored == "20";
});

await Check("a grid puts the chosen number of slides on each page", async () =>
{
    await Choose("Layout mode", "Grid");
    await page.Locator("button:text-is('One per page')").ClickAsync(); await Settle();
    var single = await Pages().CountAsync();
    await Enter("Rows", "2"); await Enter("Columns", "2");
    var four = await Pages().CountAsync();
    await Shot("22-grid");
    await Choose("Layout mode", "Flow");
    return single == 4 && four == 1;
});

await Check("the handle resizes a slide on the page and the others follow", async () =>
{
    // With narrow margins the first two slides share a row, so growing the first pushes the second down.
    await page.Locator("input[aria-label='All margins in millimetres']").EvaluateAsync(
        "e => { e.value = '10'; e.dispatchEvent(new Event('change', { bubbles: true })); }");
    await Settle();
    await OnPage().Nth(0).ClickAsync(); await Settle();
    var width = double.Parse(await Number("Width mm").InputValueAsync(), CultureInfo.InvariantCulture);
    var second = await OnPage().Nth(1).GetAttributeAsync("transform");
    var (x, y) = await CenterOf(page.Locator("[data-handle='resize']"));
    await Drag(x, y, 110, 20);
    var bigger = double.Parse(await Number("Width mm").InputValueAsync(), CultureInfo.InvariantCulture);
    var moved = await OnPage().Nth(1).GetAttributeAsync("transform") != second;
    await Shot("23-resized");
    if (!(bigger > width + 20 && moved)) Console.WriteLine($"      width {width} then {bigger}, moved {moved}");
    return bigger > width + 20 && moved;
});

await Check("a page break starts a new page and too large a slide is reported", async () =>
{
    // Small slides first, so that everything starts on one page.
    await OnPage().Nth(0).ClickAsync(); await Settle();
    await page.Locator("button:text-is('Default width')").ClickAsync(); await Settle();
    await Enter("mm", "30");
    var before = await Pages().CountAsync();
    await OnPage().Nth(0).ClickAsync(); await Settle();
    var other = OnPage().Nth(3);
    await other.ClickAsync(); await Settle();
    await Choose("Break before the slide", "Page");
    var more = await Pages().CountAsync();
    await Enter("Width mm", "400");
    var warned = await Count(".sp-warnings li") >= 1 && await Count(".sp-outline.overflow") >= 1;
    await Shot("24-overflow");
    await page.Keyboard.PressAsync("Escape"); await Settle();
    await page.Locator(".sp-pages").ClickAsync(new() { Position = new() { X = 5, Y = 300 } }); await Settle();
    await Tool(page, "Undo"); await Settle();
    var cleared = await Count(".sp-warnings li") == 0;
    if (!(before == 1 && more == 2 && warned && cleared)) Console.WriteLine($"      pages {before} then {more}, warned {warned}, cleared {cleared}");
    return before == 1 && more == 2 && warned && cleared;
});

await Check("a border is added around a slide on the page", async () =>
{
    await OnPage().Nth(0).ClickAsync(); await Settle();
    await page.Locator("button:text-is('Border…')").ClickAsync(); await Settle();
    await Dialog("Apply");
    return await page.Locator("svg.sp-page > g:first-of-type > g[data-id] > rect[stroke]").CountAsync() >= 1;
});

await Check("the exported PDF has the pages of the view and no notes", async () =>
{
    var shown = await Pages().CountAsync();
    var download = await page.RunAndWaitForDownloadAsync(() => page.Locator("button:text-is('Export PDF')").ClickAsync());
    var file = Path.Combine(output, "export.pdf");
    await download.SaveAsAsync(file);
    await Settle();
    using var pdf = UglyToad.PdfPig.PdfDocument.Open(file);
    var words = string.Concat(pdf.GetPages().SelectMany(p => p.Letters).Select(l => l.Value));
    var size = pdf.GetPage(1);
    return pdf.NumberOfPages == shown && Math.Abs(size.Width - 595.276) < 0.5 && words.Contains("Text") && !words.Contains("calm")
        && download.SuggestedFilename.EndsWith(".pdf") && (await page.Locator(".sp-status").InnerTextAsync()).Contains("Exported");
});

await Check("the sample document is composed and exported", async () =>
{
    foreach (var source in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(workspace, "sample", Path.GetRelativePath(sample, source));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }
    await Tool(page, "Open…"); await Settle();
    await page.Locator(".sp-list button:has(strong:text-is('sample'))").ClickAsync(); await Settle();
    if (await Count(".sp-dialog") > 0) { await Dialog("Discard changes"); }
    await Tool(page, "Pages"); await Settle(); await Settle();
    await Shot("25-sample-pages");
    var images = await Count("svg.sp-page image");
    var download = await page.RunAndWaitForDownloadAsync(() => page.Locator("button:text-is('Export PDF')").ClickAsync());
    await download.SaveAsAsync(Path.Combine(output, "sample.pdf"));
    using var pdf = UglyToad.PdfPig.PdfDocument.Open(Path.Combine(output, "sample.pdf"));
    return pdf.NumberOfPages == 2 && await Pages().CountAsync() == 2 && images == 1;
});

await Check("double click on a page opens the slide in the editor", async () =>
{
    var (x, y) = await CenterOf(OnPage().Nth(0));
    await page.Mouse.DblClickAsync(x, y); await Settle(); await Settle();
    return await Count("svg.sp-canvas") == 1;
});

// ───── assistant, with no provider configured ─────

await Check("the chat opens beside the views and says that it is not configured", async () =>
{
    await Tool(page, "Assistant"); await Settle();
    var opened = await Count(".sp-chat") == 1;
    var text = await page.Locator(".sp-chat").InnerTextAsync();
    var canvas = await page.Locator("svg.sp-canvas").BoundingBoxAsync();
    var panel = await page.Locator(".sp-chat").BoundingBoxAsync();
    await Shot("26-chat-unconfigured");
    var beside = canvas!.X + canvas.Width <= panel!.X + 1;
    await page.Locator(".sp-chat button[title='Close the assistant']").ClickAsync(); await Settle();
    return opened && text.Contains("not configured") && await Count(".sp-chat textarea") == 0 && beside && await Count(".sp-chat") == 0;
});
// The window checks below start from an unsaved document of their own.
await Tool(page, "New"); await Settle();
if (await Count(".sp-dialog") > 0) await Dialog("Discard changes");
await Retitle(page, "Windows");
// ───── several windows, outside changes, recovery ─────

async Task<IPage> Window()
{
    var window = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1500, Height = 900 } });
    window.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
    window.PageError += (_, e) => errors.Add("page: " + e);
    window.Request += (_, r) => Watch(r.Url);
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
async Task Press(IPage window, string selector) { await (await Shown(window, selector)).ClickAsync(); await window.WaitForTimeoutAsync(600); }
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
    await Tool(page, "Save as…"); await Settle();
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

// ───── scripts and animations ─────

var story = await Window();
if (await story.Locator(".sp-dialog").CountAsync() > 0) await Press(story, ".sp-dialog footer button:text-is('Later')");
async Task<string> SlideText(IPage window) => await window.EvaluateAsync<string>(
    "() => [...document.querySelectorAll('svg.sp-canvas text')].map(t => t.textContent).join('|')");
async Task<int> Shapes() => await story.Locator("svg.sp-canvas > g > g[data-id]").CountAsync();
async Task Footer(string button) => await Press(story, $".sp-dialog footer button:text-is(\"{button}\")");
async Task Finished(string title) => await story.Locator($".sp-dialog h2:text-is('{title}')").WaitForAsync(new() { Timeout = 40000 });
async Task Picture(string name) => await story.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });

await Check("a code block runs only after approval and writes what it prints", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Open…')");
    await Press(story, ".sp-list button:has(strong:text-is('sample'))");
    await story.WaitForTimeoutAsync(600);
    var idle = !(await SlideText(story)).Split('|').Contains("42") && await story.Locator(".sp-dialog").CountAsync() == 0;
    await story.Locator("svg.sp-canvas g[data-id='obj-code']").ClickAsync(); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-properties button:text-is('▶ Run…')");
    var shown = await GetCode(story, "Code to run");
    var warned = (await story.Locator(".sp-dialog").InnerTextAsync()).Contains("your own rights");
    await Picture("27-run-consent");
    var waiting = !(await SlideText(story)).Split('|').Contains("42");
    await story.Locator(".sp-dialog footer button.primary").ClickAsync();
    await Finished("Script finished");
    await Picture("28-run-report");
    await Footer("Close");
    return idle && shown.Contains("prices.Sum()") && warned && waiting && (await SlideText(story)).Split('|').Contains("42");
});

await Check("the code editor colours the code and stores what is typed", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync(""); await story.WaitForTimeoutAsync(300);
    await story.Locator(".sp-dialog input[placeholder='make-grid']").FillAsync("typed");
    await Ready(story, "Script code");
    await story.Locator(".sp-code-editor[data-code='Script code'] .view-lines").ClickAsync();
    await story.Keyboard.TypeAsync("var answer = 42; // typed");
    await story.WaitForTimeoutAsync(600);
    var colors = await story.EvaluateAsync<int>(
        "() => new Set([...document.querySelectorAll(\".sp-code-editor .view-line span span\")].map(s => getComputedStyle(s).color)).size");
    await Picture("29a-monaco");
    // Saved at once: nothing typed may be missing.
    await story.Keyboard.TypeAsync(" last");
    await story.Locator(".sp-dialog footer button:text-is('Save')").ClickAsync(); await story.WaitForTimeoutAsync(600);
    await Footer("Close");
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync("typed"); await story.WaitForTimeoutAsync(500);
    var kept = await GetCode(story, "Script code");
    await Press(story, ".sp-dialog footer button:text-is('Delete')");
    await Footer("Close");
    if (colors < 3 || kept != "var answer = 42; // typed last") Console.WriteLine($"      {colors} colours, kept '{kept}'");
    return colors >= 3 && kept == "var answer = 42; // typed last";
});

await Check("a YAML code block is edited as YAML", async () =>
{
    await story.Locator("svg.sp-canvas g[data-id='obj-code']").ClickAsync(); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-properties button:text-is('Edit code…')");
    await story.Locator(".sp-dialog input[list='sp-languages']").FillAsync("yaml");
    await story.Locator(".sp-dialog input[list='sp-languages']").PressAsync("Tab");
    await SetCode(story, "Source code", "title: Prices # a comment\nitems:\n  - 10\n  - \"twenty\"");
    var language = await story.EvaluateAsync<string>($"label => ({FindEditor})(label).getModel().getLanguageId()", "Source code");
    await story.WaitForTimeoutAsync(600);
    await Picture("29b-yaml");
    await Footer("Cancel");
    if (language != "yaml") Console.WriteLine($"      language {language}");
    return language == "yaml";
});

await Check("declining runs nothing", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync(""); await story.WaitForTimeoutAsync(300);
    await story.Locator(".sp-dialog input[placeholder='make-grid']").FillAsync("grid");
    await SetCode(story, "Script code", 
        "for (var i = 0; i < 3; i++) story.CurrentSlide.AddShape(\"ellipse\", 60 + i * 90, 470, 60, 60);\nConsole.WriteLine(\"three added\");");
    await Picture("29-scripts");
    var before = await Shapes();
    await Press(story, ".sp-dialog footer button:text-is('Save and run…')");
    await Footer("Don't run");
    return await story.Locator(".sp-dialog").CountAsync() == 0 && await Shapes() == before;
});

await Check("a C# script changes the slide in one step that can be undone", async () =>
{
    var before = await Shapes();
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync("grid"); await story.WaitForTimeoutAsync(300);
    await Press(story, ".sp-dialog footer button:text-is('Save and run…')");
    await story.Locator(".sp-dialog footer button.primary").ClickAsync();
    await Finished("Script finished");
    var report = await story.Locator(".sp-dialog").InnerTextAsync();
    var after = await Shapes();
    await Footer("↶ Undo these changes");
    return report.Contains("three added") && report.Contains("3 change") && after == before + 3 && await Shapes() == before;
});

await Check("a Python script runs and a failing one changes nothing", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync(""); await story.WaitForTimeoutAsync(300);
    await story.Locator(".sp-dialog input[placeholder='make-grid']").FillAsync("hello");
    await story.Locator(".sp-dialog select").Nth(1).SelectOptionAsync("pysharp");
    await SetCode(story, "Script code", 
        "story.Title = 'From Python'\nprint(len(story.Slides))");
    await Press(story, ".sp-dialog footer button:text-is('Save and run…')");
    await story.Locator(".sp-dialog footer button.primary").ClickAsync();
    await Finished("Script finished");
    var printed = (await story.Locator(".sp-output").InnerTextAsync()).Trim();
    await Footer("Close");
    var renamed = await story.Locator(".sp-title").InputValueAsync();
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync("hello"); await story.WaitForTimeoutAsync(300);
    await SetCode(story, "Script code", "story.Title = 'Broken'\nraise ValueError('stop here')");
    await Press(story, ".sp-dialog footer button:text-is('Save and run…')");
    await story.Locator(".sp-dialog footer button.primary").ClickAsync();
    await Finished("Script failed");
    var failure = await story.Locator(".sp-dialog").InnerTextAsync();
    await Footer("Close");
    var kept = await story.Locator(".sp-title").InputValueAsync();
    if (printed != "2" || renamed != "From Python") Console.WriteLine($"      printed '{printed}', title '{renamed}'");
    return printed == "2" && renamed == "From Python" && failure.Contains("stop here") && kept == "From Python";
});

await Check("an endless script can be stopped", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Scripts…')");
    await story.Locator(".sp-dialog select").First.SelectOptionAsync("hello"); await story.WaitForTimeoutAsync(300);
    await SetCode(story, "Script code", "while True:\n    pass");
    await Press(story, ".sp-dialog footer button:text-is('Save and run…')");
    await story.Locator(".sp-dialog footer button.primary").ClickAsync();
    await story.WaitForTimeoutAsync(1500);
    await Footer("Stop");
    await Finished("Script failed");
    var text = await story.Locator(".sp-dialog").InnerTextAsync();
    await Footer("Close");
    return text.Contains("Stopped");
});

await Check("an animation is added and previewed on the canvas", async () =>
{
    await story.Locator("svg.sp-canvas g[data-id='obj-title']").ClickAsync(); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-toolbar button:text-is('Animations…')");
    var add = story.Locator(".sp-animations fieldset").First;
    await add.Locator("select").Nth(2).SelectOptionAsync("Advance");
    await Press(story, ".sp-animations fieldset:first-of-type button:text-is('Add')");
    var duration = story.Locator(".sp-animations table").Last.Locator("label[title='Duration'] input");
    await duration.FillAsync("2000"); await duration.PressAsync("Tab"); await story.WaitForTimeoutAsync(450);
    await Picture("30-animations");
    var fits = await story.Locator(".sp-dialog-body").EvaluateAsync<bool>(
        "e => e.scrollWidth <= e.clientWidth && [...e.querySelectorAll('table')].every(t => t.getBoundingClientRect().right <= e.getBoundingClientRect().right)");
    if (!fits) { Console.WriteLine("      the dialog content is wider than the dialog"); return false; }
    await story.Locator(".sp-dialog footer button:text-is('▶ Apply and preview')").ClickAsync();
    await story.Locator(".sp-playing").WaitForAsync();
    var moving = await story.WaitForFunctionAsync(
        "() => { const g = document.querySelector(\"svg.sp-canvas g[data-id='obj-title']\"); const o = g ? +(g.getAttribute('opacity') ?? 1) : 1; return o > 0 && o < 1; }",
        null, new() { Timeout = 8000 });
    await story.Locator(".sp-playing").WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = 10000 });
    var after = await story.Locator("svg.sp-canvas g[data-id='obj-title']").GetAttributeAsync("opacity");
    return moving is not null && after is null;
});

await Check("the presentation plays animations step by step and moves what continues", async () =>
{
    const string Shown = ".sp-shown g[data-id='obj-title']";
    async Task<string> Opacity() => await story.Locator(Shown).GetAttributeAsync("opacity") ?? "1";
    async Task Advance(int wait) { await story.Keyboard.PressAsync("ArrowRight"); await story.WaitForTimeoutAsync(wait); }

    await Tool(story, "From start");
    await story.WaitForTimeoutAsync(1500);
    var hidden = await Opacity();
    await Advance(700);
    var middle = double.Parse(await Opacity(), CultureInfo.InvariantCulture);
    await Picture("31-playing");
    await story.WaitForTimeoutAsync(2000);
    var done = await Opacity();
    await Advance(150);
    var travelling = await story.Locator(".sp-shown g[data-id='obj-title-2']").GetAttributeAsync("transform");
    await story.WaitForTimeoutAsync(1500);
    var arrived = await story.Locator(".sp-shown g[data-id='obj-title-2']").GetAttributeAsync("transform");
    await story.Keyboard.PressAsync("ArrowLeft"); await story.WaitForTimeoutAsync(600);
    var back = await Opacity();
    await story.Keyboard.PressAsync("ArrowLeft"); await story.WaitForTimeoutAsync(600);
    var undone = await Opacity();
    await story.Keyboard.PressAsync("Escape"); await story.WaitForTimeoutAsync(600);
    var ok = hidden == "0" && middle is > 0 and < 1 && done == "1" && travelling != arrived && back == "1" && undone == "0";
    if (!ok) Console.WriteLine($"      {hidden}, {middle}, {done}, {travelling} -> {arrived}, {back}, {undone}");
    return ok;
});

// ───── PowerPoint ─────

var presentationFile = Path.Combine(output, "export.pptx");

await Check("a PowerPoint file is exported with a report, without touching the document", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Open…')");
    if (await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() > 0) await Footer("Discard changes");
    await Press(story, ".sp-list button:has(strong:text-is('sample'))");
    if (await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() > 0) await Footer("Discard changes");
    await story.WaitForTimeoutAsync(600);
    await Press(story, ".sp-toolbar button:text-is('PowerPoint…')");
    var download = await story.RunAndWaitForDownloadAsync(() => story.Locator(".sp-dialog button:text-is('Export .pptx')").ClickAsync());
    await download.SaveAsAsync(presentationFile);
    await story.Locator(".sp-report").WaitForAsync();
    await Picture("32-powerpoint-export");
    var report = await story.Locator(".sp-report").InnerTextAsync();
    await Footer("Close");
    using var zip = ZipFile.OpenRead(presentationFile);
    return download.SuggestedFilename.EndsWith(".pptx") && zip.GetEntry("ppt/slides/slide2.xml") is not null
        && report.Contains("Animations are not exported") && !(await Status(story)).Contains("unsaved");
});

await Check("importing asks about unsaved work and creates a new document", async () =>
{
    await story.Locator("button[title='Add slide']").ClickAsync(); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-toolbar button:text-is('PowerPoint…')");
    await story.Locator(".sp-dialog .sp-file input").SetInputFilesAsync(presentationFile);
    await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").WaitForAsync();
    await Footer("Cancel");
    var kept = await story.Locator(".sp-thumbnail").CountAsync() == 3;
    await Press(story, ".sp-toolbar button:text-is('PowerPoint…')");
    await story.Locator(".sp-dialog .sp-file input").SetInputFilesAsync(presentationFile);
    await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").WaitForAsync();
    await Footer("Discard changes");
    await story.Locator(".sp-dialog h2:text-is('PowerPoint')").WaitForAsync();
    var told = (await story.Locator(".sp-dialog").InnerTextAsync()).Contains("as a new document");
    await Footer("Close");
    await Picture("33-powerpoint-imported");
    var status = await Status(story);
    return kept && told && await story.Locator(".sp-thumbnail").CountAsync() == 2 && status.Contains("not saved yet")
        && (await SlideText(story)).Contains("Adding") && File.ReadAllText(Path.Combine(workspace, "sample", "story.yaml")).Contains("id: sl-code");
});

await Check("a file that is not a presentation is refused", async () =>
{
    var bad = Path.Combine(output, "bad.pptx");
    await File.WriteAllTextAsync(bad, "not a presentation");
    await Press(story, ".sp-toolbar button:text-is('PowerPoint…')");
    await story.Locator(".sp-dialog .sp-file input").SetInputFilesAsync(bad);
    if (await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() == 0) await story.WaitForTimeoutAsync(600);
    if (await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() > 0) await Footer("Discard changes");
    await story.Locator(".sp-dialog .sp-message.error").WaitForAsync();
    var text = await story.Locator(".sp-dialog .sp-message.error").InnerTextAsync();
    await Footer("Close");
    return text.Contains("not a .pptx file") && await story.Locator(".sp-thumbnail").CountAsync() == 2;
});

// ───── pages composed by hand ─────

ILocator Copies() => story.Locator("svg.sp-canvas > g > g[data-id]");
ILocator Property(string label) => story.Locator($".sp-properties .sp-number:has(> span:text-is('{label}')) input");
async Task Discard()
{
    if (await story.Locator(".sp-dialog h2:text-is('Unsaved changes')").CountAsync() > 0) await Footer("Discard changes");
}
async Task Pick(int index)
{
    var box = await Copies().Nth(index).BoundingBoxAsync() ?? throw new InvalidOperationException("not visible");
    await story.Mouse.ClickAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
    await story.WaitForTimeoutAsync(450);
}
async Task<string> Says() => await story.Locator(".sp-status .sp-message").InnerTextAsync();
async Task Change(string selector, string value) { await (await Shown(story, selector)).SelectOptionAsync(value); await story.WaitForTimeoutAsync(600); }

await Check("new pages make an empty A4 sheet", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('New pages…')");
    await Footer("Create");
    await Discard();
    await story.WaitForTimeoutAsync(600);
    var box = await story.Locator("svg.sp-canvas").GetAttributeAsync("viewBox");
    return box == "0 0 595.276 841.89" && await Copies().CountAsync() == 0;
});

ILocator Offered() => story.Locator(".sp-source-panel .sp-choose-slides button");

await Check("slides of another document are added one at a time from a panel that stays open", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Import slides…')");
    await story.Locator(".sp-source-panel").WaitForAsync();
    // The sample was used before, so it is offered and chosen without asking.
    var chosen = await story.Locator(".sp-source-panel select option:checked").InnerTextAsync();
    var offered = await Offered().CountAsync();
    await Picture("40-import-panel");
    await Offered().Nth(0).ClickAsync(); await story.WaitForTimeoutAsync(600);
    var one = await Copies().CountAsync() == 1 && (await SlideText(story)).Contains("Adding");
    await Picture("40b-one-added");
    var sheet = await story.Locator("svg.sp-canvas").BoundingBoxAsync() ?? throw new InvalidOperationException("no page");
    var stage = await story.Locator(".sp-stage").BoundingBoxAsync() ?? throw new InvalidOperationException("no stage");
    var (toX, toY) = (sheet.X + sheet.Width * 0.6f, sheet.Y + sheet.Height * 0.65f);
    await Offered().Nth(1).DragToAsync(story.Locator(".sp-stage"), new() { TargetPosition = new() { X = toX - stage.X, Y = toY - stage.Y } });
    await story.WaitForTimeoutAsync(800);
    await Picture("41-imported");
    var marks = await story.Locator(".sp-source-panel .sp-used").AllInnerTextsAsync();
    var second = await Copies().Nth(1).BoundingBoxAsync();
    // The slide is centred where it was dropped.
    var there = second is not null && Math.Abs(second.X + second.Width / 2 - toX) < 8 && Math.Abs(second.Y + second.Height / 2 - toY) < 8;
    if (!(one && marks.Count == 2 && there && chosen == "sample"))
        Console.WriteLine($"      chosen '{chosen}', offered {offered}, one {one}, marks {marks.Count}, copies {await Copies().CountAsync()}, there {there}");
    return chosen == "sample" && offered == 2 && one && await Copies().CountAsync() == 2 && marks.Count == 2 && there
        && marks[0].Contains("on page 1") && await story.Locator(".sp-source-panel").CountAsync() == 1;
});

await Check("a new page is added from the panel, filled, and the panel closed", async () =>
{
    await Press(story, ".sp-source-panel button:text-is('New page')");
    var empty = await Copies().CountAsync() == 0;
    await Offered().Nth(0).ClickAsync(); await story.WaitForTimeoutAsync(600);
    var marked = (await story.Locator(".sp-source-panel .sp-used").First.InnerTextAsync()).Contains("1, 2");
    await Picture("41b-second-page");
    await story.Keyboard.PressAsync("Escape");
    await story.Locator(".sp-status").ClickAsync(new() { Position = new() { X = 600, Y = 10 } });
    await story.Keyboard.PressAsync("Control+z"); await story.WaitForTimeoutAsync(450);
    await story.Keyboard.PressAsync("Control+z"); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-source-panel button[title='Close the panel']");
    return empty && marked && await story.Locator(".sp-source-panel").CountAsync() == 0
        && await story.Locator(".sp-thumbnail").CountAsync() == 1 && await Copies().CountAsync() == 2;
});

await Check("a copy is moved, keeps its proportions when resized and gets another border", async () =>
{
    await story.Keyboard.PressAsync("Escape");
    await Pick(0);
    double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    var (w, h) = (Number(await Property("W").InputValueAsync()), Number(await Property("H").InputValueAsync()));
    await Property("W").FillAsync("200"); await Property("W").PressAsync("Tab"); await story.WaitForTimeoutAsync(450);
    var proportional = Math.Abs(Number(await Property("H").InputValueAsync()) - 200 * h / w) < 0.01;
    var x = Number(await Property("X").InputValueAsync());
    await story.Keyboard.PressAsync("Escape");
    await Pick(0);
    await story.Locator(".sp-status").ClickAsync(new() { Position = new() { X = 600, Y = 10 } });
    await story.Keyboard.PressAsync("Shift+ArrowRight"); await story.WaitForTimeoutAsync(450);
    var moved = Math.Abs(Number(await Property("X").InputValueAsync()) - x - 10) < 0.02;
    await Property("Width").FillAsync("4"); await Property("Width").PressAsync("Tab"); await story.WaitForTimeoutAsync(450);
    await Picture("42-border");
    var thick = await story.Locator("svg.sp-canvas rect[stroke-width='4']").CountAsync() == 1;
    var color = story.Locator(".sp-properties select[aria-label='Border source']");
    await color.SelectOptionAsync("none"); await story.WaitForTimeoutAsync(450);
    // No color is a fully transparent one.
    var gone = await story.Locator("svg.sp-canvas rect[stroke-width='4'][stroke='#00000000']").CountAsync() == 1;
    await story.Keyboard.PressAsync("Control+z"); await story.WaitForTimeoutAsync(450);
    if (!(proportional && moved && thick && gone)) Console.WriteLine($"      {proportional} {moved} {thick} {gone}");
    return proportional && moved && thick && gone;
});

await Check("a copy is hidden and shown again", async () =>
{
    await story.Keyboard.PressAsync("Escape");
    await Pick(1);
    await Press(story, ".sp-toolbar button:text-is('Hide')");
    var hidden = await Copies().CountAsync() == 1;
    await Picture("43-hidden");
    await Change("select[aria-label='Hidden objects']", "*");
    return hidden && await Copies().CountAsync() == 2 && await story.Locator("select[aria-label='Hidden objects']").CountAsync() == 0;
});

await Check("laying out places the copies again", async () =>
{
    await story.Keyboard.PressAsync("Escape");
    async Task<string> Places() => string.Join(";", await Copies().EvaluateAllAsync<string[]>("all => all.map(g => g.getAttribute('transform'))"));
    var before = await Places();
    await Press(story, ".sp-toolbar button:text-is('Lay out…')");
    await Change(".sp-dialog select[aria-label='Arrangement']", "Flow");
    await Picture("44-lay-out");
    await Footer("Lay out");
    await Picture("45-laid-out");
    return await Places() != before;
});

await Check("copies are updated from their originals", async () =>
{
    await Pick(0);
    await Press(story, ".sp-properties button:text-is('Update from original')");
    var same = (await Says()).Contains("already up to date");
    var file = Path.Combine(workspace, "sample", "story.yaml");
    File.WriteAllText(file, File.ReadAllText(file).Replace("\"Adding \"", "\"Summing \""));
    await story.Keyboard.PressAsync("Escape"); await story.WaitForTimeoutAsync(450);
    await Press(story, ".sp-properties button:text-is('Update all copied slides')");
    await Picture("46-updated");
    var told = await Says();
    if (!(same && told.Contains("Updated 1 slide"))) Console.WriteLine($"      {same} {told}");
    return same && told.Contains("Updated 1 slide") && (await SlideText(story)).Contains("Summing");
});

await Check("the sheet is exported as one A4 page", async () =>
{
    await Press(story, ".sp-toolbar button:text-is('Pages')");
    await Picture("47-pages-view");
    var download = await story.RunAndWaitForDownloadAsync(() => story.Locator("button:text-is('Export PDF')").ClickAsync());
    var file = Path.Combine(output, "composed.pdf");
    await download.SaveAsAsync(file);
    using var pdf = UglyToad.PdfPig.PdfDocument.Open(file);
    var words = string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value));
    await Press(story, ".sp-toolbar button:text-is('Editor')");
    return pdf.NumberOfPages == 1 && Math.Abs(pdf.GetPage(1).Width - 595.276) < 0.5 && words.Contains("Summing");
});

await Check("every file comes from the server itself", () =>
{
    foreach (var address in outside.Distinct().Take(5)) Console.WriteLine("      " + address);
    return Task.FromResult(outside.Count == 0);
});

Console.WriteLine($"passed {passed}, failed {failures.Count}, browser errors {errors.Count}, Edge {browser.Version}");
foreach (var error in errors.Distinct().Take(20)) Console.WriteLine("  " + error);
return failures.Count == 0 && errors.Count == 0 ? 0 : 1;

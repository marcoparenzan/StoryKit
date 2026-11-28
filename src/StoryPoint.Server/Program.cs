using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.AspNetCore.Components;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Export.Pdf;
using StoryPoint.Highlighting;
using StoryPoint.Interop.Pptx;
using StoryPoint.Rendering;
using StoryPoint.Scripting;
using StoryPoint.Server.Components;
using StoryPoint.Speech;
using StoryPoint.Speech.Azure;
using StoryPoint.Text;
using StoryPoint.UI;

var builder = WebApplication.CreateBuilder(args);
// Static files of the UI library are also needed when running the build output outside the Development environment.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
// Edited text travels from the browser in one message.
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);

var workspace = builder.Configuration["StoryPoint:Workspace"] is { Length: > 0 } configured
    ? configured
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StoryPoint");

var recovery = builder.Configuration["StoryPoint:Recovery"] is { Length: > 0 } folder
    ? folder
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoryPoint", "recovery");

builder.Services.AddSingleton(new Workspace(workspace));
builder.Services.AddSingleton(_ => new FontLibrary(Path.Combine(AppContext.BaseDirectory, "fonts")));
builder.Services.AddSingleton<ICodeHighlighter, TextMateHighlighter>();
builder.Services.AddSingleton<SlideRenderer>();
builder.Services.AddSingleton<PageRenderer>();
builder.Services.AddSingleton<IPdfExporter, PdfExporter>();
builder.Services.AddSingleton<IPresentationConverter, PptxConverter>();
builder.Services.AddSingleton<AssetStore>();
builder.Services.AddSingleton<SlideMarkup>();
// Settings of the model and speech services kept in a file elsewhere on this computer can be pointed to by its path.
// Only the sections of those services are read; the file and its keys never enter the repository or a document.
if (builder.Configuration["StoryPoint:AiConfigFile"] is { Length: > 0 } aiFile && File.Exists(aiFile))
{
    var external = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(aiFile), optional: false).Build();
    foreach (var section in new[] { FoundryAssistant.Section, AzureSpeechRecognizer.Section })
        builder.Configuration.AddInMemoryCollection(external.GetSection(section).AsEnumerable().Where(p => p.Value is not null));
}
builder.Services.AddSingleton<ISpeechRecognizer>(_ => AzureSpeechRecognizer.Create(builder.Configuration));
builder.Services.AddSingleton<IAssistant>(_ => FoundryAssistant.Create(builder.Configuration));
builder.Services.AddSingleton(services => new AssistantTurn(
    services.GetRequiredService<IAssistant>(),
    services.GetRequiredService<FontLibrary>().Families,
    (styles, text) => services.GetRequiredService<SlideRenderer>().LayoutText(styles, text).Overflows));
builder.Services.AddSingleton<DocumentLocks>();
builder.Services.AddSingleton(new RecoveryStore(recovery));
// Scripts run in a separate process, limited in time and memory, and only when the user agrees.
builder.Services.AddSingleton<IScriptRunner>(_ =>
    new ProcessScriptRunner(Path.Combine(AppContext.BaseDirectory, "StoryPoint.ScriptWorker.dll"), ScriptLimits.Default));
// One editor per browser window; disposing it with the window keeps unsaved work recoverable.
builder.Services.AddScoped<EditorController>();

var app = builder.Build();

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error", createScopeForErrors: true);

// This host is for one user on one machine: it has no authentication, so it refuses remote callers.
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    context.Response.Headers.XContentTypeOptions = "nosniff";
    await next();
});

app.UseAntiforgery();
app.MapStaticAssets();

app.MapGet($"/{AssetStore.Route}/{{hash}}", (string hash, AssetStore assets, HttpResponse response) =>
{
    if (assets.Find(hash) is not { } asset) return Results.NotFound();
    // An SVG opened on its own must not run scripts with the rights of the application.
    response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'";
    response.Headers.CacheControl = "private, max-age=31536000, immutable";
    return Results.Bytes(ImmutableCollectionsMarshal.AsArray(asset.Bytes)!, asset.MediaType);
});

app.MapGet("/_fonts.css", (FontLibrary fonts) =>
{
    var css = new StringBuilder();
    foreach (var face in fonts.Faces)
        css.Append($"@font-face{{font-family:'{SvgWriter.FontFamily(face.Family)}';src:url('_fonts/{face.FileName}') format('truetype');")
           .Append($"font-weight:{(face.Bold ? "bold" : "normal")};font-style:{(face.Italic ? "italic" : "normal")};font-display:block}}\n");
    return Results.Text(css.ToString(), "text/css");
});

app.MapGet("/_fonts/{file}", (string file, FontLibrary fonts) =>
    fonts.Faces.FirstOrDefault(f => f.FileName == file) is { } face
        ? Results.File(Path.GetFullPath(Path.Combine(fonts.Folder, face.FileName)), "font/ttf")
        : Results.NotFound());

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(EditorController).Assembly);

app.Logger.LogInformation("Documents are kept in {Workspace}", workspace);
app.Logger.LogInformation("Recovery copies are kept in {Recovery}", recovery);
var assistant = app.Services.GetRequiredService<IAssistant>();
if (assistant.Unavailable is { } reason) app.Logger.LogInformation("{Reason}", reason);
else app.Logger.LogInformation("The assistant uses the model {Model}", assistant.Name);
var speech = app.Services.GetRequiredService<ISpeechRecognizer>();
if (speech.Unavailable is { } silent) app.Logger.LogInformation("{Reason}", silent);
else app.Logger.LogInformation("Speech input listens for {Language}", speech.Language);
app.Run();

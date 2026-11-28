using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.AspNetCore.Components;
using StoryPoint.Application;
using StoryPoint.Export.Pdf;
using StoryPoint.Highlighting;
using StoryPoint.Rendering;
using StoryPoint.Server.Components;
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
builder.Services.AddSingleton<AssetStore>();
builder.Services.AddSingleton<SlideMarkup>();
builder.Services.AddSingleton<DocumentLocks>();
builder.Services.AddSingleton(new RecoveryStore(recovery));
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
app.Run();

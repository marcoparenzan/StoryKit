using System.Net;
using StoryKit.Hosting;
using Microsoft.AspNetCore.Components;
using StoryPoint.Hosting;
using StoryPoint.Server.Components;
using StoryPoint.UI;

var builder = AsCommand.Builder(args);
// Static files of the UI library are also needed when running the build output outside the Development environment.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
// Edited text travels from the browser in one message.
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);

StoryPointHost.AddServiceSettings(builder.Configuration);
builder.Services.AddStoryPoint(builder.Configuration);
builder.Services.AddSingleton<PageFiles>();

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

app.MapGet($"/{AssetStore.Route}/{{hash}}", (string hash, PageFiles files, HttpResponse response) =>
    Serve($"{AssetStore.Route}/{hash}", files, response));
app.MapGet("/_fonts.css", (PageFiles files, HttpResponse response) => Serve("_fonts.css", files, response));
app.MapGet("/_fonts/{file}", (string file, PageFiles files, HttpResponse response) => Serve("_fonts/" + file, files, response));

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(EditorController).Assembly);

StoryPointHost.Describe(app.Services, app.Configuration, app.Logger);
AsCommand.Run(app, args, 5210);

static IResult Serve(string path, PageFiles files, HttpResponse response)
{
    if (files.Find(path) is not { } file) return Results.NotFound();
    if (file.Sandboxed)
    {
        response.Headers.ContentSecurityPolicy = PageFiles.SandboxPolicy;
        // Pictures are addressed by the hash of their content.
        response.Headers.CacheControl = "private, max-age=31536000, immutable";
    }
    return Results.Bytes(file.Content, file.MediaType);
}

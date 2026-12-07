using System.Net;
using StoryKit.Hosting;
using StoryImages;
using StoryImages.Server;
using StoryImages.Server.Components;
using StoryImages.UI;

var builder = AsCommand.Builder(args);
// Static files of the UI libraries are also needed when running the build output outside the Development environment.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);

ServiceSettings.Add(builder.Configuration, FoundryAssistant.Section);
// A folder of the user profile, not "Documents", which Windows often moves into a synchronized folder.
var folder = builder.Configuration["StoryImages:Library"] is { Length: > 0 } configured
    ? configured
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "StoryImages");
// The project to open at start, a full path or the name of a folder of projects; another can be chosen in the window.
var project = builder.Configuration["StoryImages:Project"];
// For checking the interface without models and without cost; never outside development.
var test = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("StoryImages:TestModels");
builder.Services.AddSingleton<IAssistant>(_ => test ? new TestAssistant() : FoundryAssistant.Create(builder.Configuration, "StoryImages"));
builder.Services.AddSingleton<IImageMaker>(_ => test ? new TestImageMaker() : FoundryImageMaker.Create(builder.Configuration));
builder.Services.AddSingleton<SetAssistant>();
builder.Services.AddSingleton<DocumentLocks>();
builder.Services.AddSingleton<PictureStore>();
// One controller per window, each free to choose its own folder of sets.
builder.Services.AddScoped(provider =>
{
    var controller = new ImagesController(new ImageLibrary(folder), provider.GetRequiredService<SetAssistant>(),
        provider.GetRequiredService<IImageMaker>(), provider.GetRequiredService<DocumentLocks>(),
        font: Path.Combine(AppContext.BaseDirectory, "fonts", "DejaVuSans.ttf"));
    if (project is { Length: > 0 }) controller.OpenProject(Path.Combine(folder, project));
    return controller;
});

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
app.MapGet($"/{PictureStore.Route}/{{hash}}", (string hash, PictureStore store, HttpResponse response) =>
{
    if (store.Find(hash) is not { } bytes) return Results.NotFound();
    // Pictures are addressed by the hash of their content.
    response.Headers.CacheControl = "private, max-age=31536000, immutable";
    return Results.Bytes(bytes, "image/png");
});
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(ImagesController).Assembly);

app.Logger.LogInformation("Image sets are kept in {Folder}", folder);
var assistant = app.Services.GetRequiredService<IAssistant>();
if (assistant.Unavailable is { } reason) app.Logger.LogInformation("{Reason}", reason);
else app.Logger.LogInformation("The assistant uses the model {Model}", assistant.Name);
var maker = app.Services.GetRequiredService<IImageMaker>();
if (maker.Unavailable is { } blank) app.Logger.LogInformation("{Reason}", blank);
else app.Logger.LogInformation("Pictures are made by the model {Model}", maker.Name);
AsCommand.Run(app, args, 5230);

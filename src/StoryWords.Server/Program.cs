using System.Net;
using StoryKit.Hosting;
using StoryWords;
using StoryWords.Server;
using StoryWords.Server.Components;
using StoryWords.UI;

var builder = AsCommand.Builder(args);
// Static files of the UI libraries are also needed when running the build output outside the Development environment.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
// A message being written travels from the browser in one piece.
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);

ServiceSettings.Add(builder.Configuration, FoundryAssistant.Section);
// A folder of the user profile, not "Documents", which Windows often moves into a synchronized folder.
var folder = builder.Configuration["StoryWords:Folder"] is { Length: > 0 } configured
    ? configured
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "StoryWords");
// The project to open at start, a full path or the name of a folder of projects.
var project = builder.Configuration["StoryWords:Project"];
builder.Services.AddSingleton<DocumentLocks>();
// For checking the interface without a model and without cost; never outside development.
var test = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("StoryWords:TestAssistant");
builder.Services.AddSingleton<IAssistant>(_ => test ? new TestAssistant() : FoundryAssistant.Create(builder.Configuration, "StoryWords"));
builder.Services.AddSingleton<WordsAssistant>();
// The pictures of the scenes are kept in a project of StoryImages and made by its image model.
var pictures = builder.Configuration["StoryImages:Library"] is { Length: > 0 } library
    ? library
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "StoryImages");
if (!test) builder.Services.AddSingleton<IImageMaker>(_ => FoundryImageMaker.Create(builder.Configuration));
// One controller per window.
builder.Services.AddScoped(provider =>
{
    var controller = new WordsController(folder, provider.GetRequiredService<WordsAssistant>(), provider.GetRequiredService<DocumentLocks>())
    {
        PicturesHome = pictures,
        Painter = provider.GetService<IImageMaker>(),
    };
    if (project is { Length: > 0 }) controller.Open(Path.Combine(folder, project));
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
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(WordsController).Assembly);

app.Logger.LogInformation("Projects are kept in {Folder}", folder);
var assistant = app.Services.GetRequiredService<IAssistant>();
if (assistant.Unavailable is { } reason) app.Logger.LogInformation("{Reason}", reason);
else app.Logger.LogInformation("The assistant uses the model {Model}", assistant.Name);
AsCommand.Run(app, args, 5220);

using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using StoryPoint.AI;
using StoryPoint.AI.AgentFramework;
using StoryPoint.Application;
using StoryPoint.Export.Pdf;
using StoryPoint.Highlighting;
using StoryPoint.Interop.Pptx;
using StoryPoint.Rendering;
using StoryPoint.Scripting;
using StoryPoint.Speech;
using StoryPoint.Speech.Azure;
using StoryPoint.Text;
using StoryPoint.UI;

namespace StoryPoint.Hosting;

/// <summary>
/// The composition of the application, shared by the hosts. A host copies the fonts and the script worker next to its
/// own program, serves the fonts and the pictures to the page, and may register its own <see cref="AssetStore"/> first.
/// </summary>
public static class StoryPointHost
{
    /// <summary>
    /// Settings of the model and speech services kept in a file elsewhere on this computer can be pointed to by its path
    /// (<c>StoryPoint:AiConfigFile</c>). Only the sections of those services are read; the file and its keys never enter
    /// the repository or a document.
    /// </summary>
    public static void AddServiceSettings(IConfigurationManager configuration)
    {
        if (configuration["StoryPoint:AiConfigFile"] is not { Length: > 0 } file || !File.Exists(file)) return;
        var external = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file), optional: false).Build();
        foreach (var section in new[] { FoundryAssistant.Section, AzureSpeechRecognizer.Section })
            configuration.AddInMemoryCollection(external.GetSection(section).AsEnumerable().Where(p => p.Value is not null));
    }

    /// <summary>
    /// Where documents are kept unless the settings say otherwise: a folder of the user profile. Not "Documents", which
    /// Windows often moves into a synchronized folder such as OneDrive.
    /// </summary>
    public static string WorkspaceFolder(IConfiguration configuration) =>
        configuration["StoryPoint:Workspace"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "StoryPoint");

    public static string RecoveryFolder(IConfiguration configuration) =>
        configuration["StoryPoint:Recovery"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoryPoint", "recovery");

    /// <summary>Registers the services of the editor: one editor per window, the rest shared.</summary>
    public static IServiceCollection AddStoryPoint(this IServiceCollection services, IConfiguration configuration)
    {
        var program = AppContext.BaseDirectory;
        services.AddSingleton(new Workspace(WorkspaceFolder(configuration)));
        services.AddSingleton(new RecoveryStore(RecoveryFolder(configuration)));
        // The list of recent documents is kept beside the recovery copies.
        services.AddSingleton(new RecentDocuments(Path.Combine(
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(RecoveryFolder(configuration))))!, "recent.txt")));
        services.AddSingleton<DocumentLocks>();
        services.AddSingleton(_ => new FontLibrary(Path.Combine(program, "fonts")));
        services.AddSingleton<ICodeHighlighter, TextMateHighlighter>();
        services.AddSingleton<SlideRenderer>();
        services.AddSingleton<PageRenderer>();
        services.AddSingleton<IPdfExporter, PdfExporter>();
        services.AddSingleton<IPresentationConverter, PptxConverter>();
        services.TryAddSingleton<AssetStore>();
        services.AddSingleton<SlideMarkup>();
        services.AddSingleton<ISpeechRecognizer>(_ => AzureSpeechRecognizer.Create(configuration));
        services.AddSingleton<IAssistant>(_ => FoundryAssistant.Create(configuration));
        services.AddSingleton<IPictureGenerator>(_ => FoundryImages.Create(configuration));
        services.AddSingleton(provider => new AssistantTurn(
            provider.GetRequiredService<IAssistant>(),
            provider.GetRequiredService<FontLibrary>().Families,
            (styles, text) => provider.GetRequiredService<SlideRenderer>().LayoutText(styles, text).Overflows,
            provider.GetRequiredService<IPictureGenerator>()));
        // Scripts run in a separate process, limited in time and memory, and only when the user agrees.
        services.AddSingleton<IScriptRunner>(_ =>
            new ProcessScriptRunner(Path.Combine(program, "StoryPoint.ScriptWorker.dll"), ScriptLimits.Default));
        // One editor per window; disposing it with the window keeps unsaved work recoverable.
        services.AddScoped<EditorController>();
        return services;
    }

    /// <summary>Says where documents are kept and which services are configured, without any secret.</summary>
    public static void Describe(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        logger.LogInformation("Documents are kept in {Workspace}", WorkspaceFolder(configuration));
        logger.LogInformation("Recovery copies are kept in {Recovery}", RecoveryFolder(configuration));
        var assistant = services.GetRequiredService<IAssistant>();
        if (assistant.Unavailable is { } reason) logger.LogInformation("{Reason}", reason);
        else logger.LogInformation("The assistant uses the model {Model}", assistant.Name);
        var pictures = services.GetRequiredService<IPictureGenerator>();
        if (pictures.Unavailable is { } blank) logger.LogInformation("{Reason}", blank);
        else logger.LogInformation("Pictures are generated by the model {Model}", pictures.Name);
        var speech = services.GetRequiredService<ISpeechRecognizer>();
        if (speech.Unavailable is { } silent) logger.LogInformation("{Reason}", silent);
        else logger.LogInformation("Speech input listens for {Language}", speech.Language);
    }

    /// <summary>The style sheet that declares the bundled fonts, with addresses relative to the page.</summary>
    public static string FontStyleSheet(FontLibrary fonts)
    {
        var css = new StringBuilder();
        foreach (var face in fonts.Faces)
            css.Append($"@font-face{{font-family:'{SvgWriter.FontFamily(face.Family)}';src:url('_fonts/{face.FileName}') format('truetype');")
               .Append($"font-weight:{(face.Bold ? "bold" : "normal")};font-style:{(face.Italic ? "italic" : "normal")};font-display:block}}\n");
        return css.ToString();
    }
}

/// <summary>A file the page asks for that the application makes or keeps in memory.</summary>
public sealed record PageFile(string MediaType, byte[] Content, bool Sandboxed = false);

/// <summary>The files of the page that are not static: the font style sheet, the fonts and the pictures of documents.</summary>
public sealed class PageFiles(FontLibrary fonts, AssetStore assets)
{
    /// <summary>An SVG opened on its own must not run scripts with the rights of the application.</summary>
    public const string SandboxPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'";

    /// <summary>The file at a path relative to the page, or null when the path is not one of these.</summary>
    public PageFile? Find(string path)
    {
        if (path == "_fonts.css") return new PageFile("text/css", Encoding.UTF8.GetBytes(StoryPointHost.FontStyleSheet(fonts)));
        if (path.StartsWith("_fonts/", StringComparison.Ordinal))
            // Only the names of the bundled fonts are accepted, so no path can leave their folder.
            return fonts.Faces.FirstOrDefault(f => f.FileName == path["_fonts/".Length..]) is { } face
                ? new PageFile("font/ttf", File.ReadAllBytes(Path.Combine(fonts.Folder, face.FileName)))
                : null;
        if (path.StartsWith(AssetStore.Route + "/", StringComparison.Ordinal))
            return assets.Find(path[(AssetStore.Route.Length + 1)..]) is { } asset
                ? new PageFile(asset.MediaType, [.. asset.Bytes], Sandboxed: true)
                : null;
        return null;
    }
}

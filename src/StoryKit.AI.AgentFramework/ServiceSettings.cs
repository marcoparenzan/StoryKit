using Microsoft.Extensions.Configuration;

namespace StoryKit.AI.AgentFramework;

public static class ServiceSettings
{
    /// <summary>
    /// Settings of services kept in a file elsewhere on this computer can be pointed to by its path
    /// (<c>StoryKit:AiConfigFile</c>, or the earlier name <c>StoryPoint:AiConfigFile</c>); without either, the
    /// configuration of RalfAI is used (<c>RALFAI_CONFIG_PATH</c>, a file or its folder). Only the named sections are
    /// read; the file and its keys never enter the repository or a document.
    /// </summary>
    public static void Add(IConfigurationManager configuration, params string[] sections)
    {
        var file = new[] { configuration["StoryKit:AiConfigFile"], configuration["StoryPoint:AiConfigFile"], RalfFile(configuration["RALFAI_CONFIG_PATH"]) }
            .FirstOrDefault(path => path is { Length: > 0 });
        if (file is null || !File.Exists(file)) return;
        var external = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file), optional: false).Build();
        foreach (var section in sections)
            configuration.AddInMemoryCollection(external.GetSection(section).AsEnumerable().Where(p => p.Value is not null));
    }

    // As RalfAI reads it: the file, or the folder that holds config.json or appsettings.json.
    private static string? RalfFile(string? path)
    {
        if (path is not { Length: > 0 }) return null;
        var full = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!Directory.Exists(full)) return full;
        return new[] { "config.json", "appsettings.json" }.Select(name => Path.Combine(full, name)).FirstOrDefault(File.Exists);
    }
}

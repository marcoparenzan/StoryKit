using Microsoft.Extensions.Configuration;

namespace StoryKit.AI.AgentFramework;

public static class ServiceSettings
{
    /// <summary>
    /// Settings of services kept in a file elsewhere on this computer can be pointed to by its path
    /// (<c>StoryKit:AiConfigFile</c>, or the earlier name <c>StoryPoint:AiConfigFile</c>). Only the named sections are
    /// read; the file and its keys never enter the repository or a document.
    /// </summary>
    public static void Add(IConfigurationManager configuration, params string[] sections)
    {
        var file = configuration["StoryKit:AiConfigFile"] is { Length: > 0 } shared ? shared : configuration["StoryPoint:AiConfigFile"];
        if (file is not { Length: > 0 } || !File.Exists(file)) return;
        var external = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(file), optional: false).Build();
        foreach (var section in sections)
            configuration.AddInMemoryCollection(external.GetSection(section).AsEnumerable().Where(p => p.Value is not null));
    }
}

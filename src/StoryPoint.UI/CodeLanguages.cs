namespace StoryPoint.UI;

/// <summary>The names documents give to languages, mapped to those the code editor knows.</summary>
public static class CodeLanguages
{
    /// <summary>The choices offered for a code block.</summary>
    public static readonly IReadOnlyList<string> Offered =
        ["csharp", "python", "javascript", "typescript", "json", "xml", "yaml", "html", "css", "sql", "powershell", "fsharp", "cpp", "java"];

    /// <summary>The editor language for a name; plain text when it is not known.</summary>
    public static string Of(string name)
    {
        var lower = name.Trim().ToLowerInvariant();
        return lower switch
        {
            "c#" or "cs" or "csx" => "csharp",
            "pysharp" or "py" => "python",
            "js" => "javascript",
            "ts" => "typescript",
            "yml" => "yaml",
            "ps1" or "pwsh" => "powershell",
            "f#" => "fsharp",
            "c++" => "cpp",
            "markdown" or "md" => "markdown",
            _ => Offered.Contains(lower) ? lower : "plaintext",
        };
    }
}

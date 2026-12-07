using System.Text.RegularExpressions;

namespace StoryWords;

/// <summary>
/// What a scene says, read from lines such as "Presenti: …". Other applications use it to know who and what is in a
/// scene and which words are for the audience.
/// </summary>
/// <param name="Rest">Every line but the action, the sentence for the audience and the scene as told.</param>
/// <param name="Told">How the scene is told: all that follows the line "Racconto:", at the end of the text.</param>
public sealed partial record SceneText(string Setting, string Present, string Objects, string Action, string Line, string Rest, string Told = "")
{
    private static bool StartsTold(string line) => line.TrimStart().StartsWith("Racconto:", StringComparison.OrdinalIgnoreCase)
        || line.TrimStart().StartsWith("Told:", StringComparison.OrdinalIgnoreCase);

    private static (string Before, string Told) Split(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        var at = lines.FindIndex(StartsTold);
        if (at < 0) return (string.Join('\n', lines), "");
        var first = lines[at][(lines[at].IndexOf(':') + 1)..];
        return (string.Join('\n', lines.Take(at)).TrimEnd(), string.Join('\n', lines.Skip(at + 1).Prepend(first)).Trim());
    }

    /// <summary>The text of a scene without the way it is told.</summary>
    public static string WithoutTold(string text) => Split(text).Before.Trim();

    /// <summary>The text of a scene with this as the way it is told, in place of an earlier one.</summary>
    public static string WithTold(string text, string told)
    {
        var (before, _) = Split(text);
        var label = before.Contains("Action:", StringComparison.OrdinalIgnoreCase) ? "Told" : "Racconto";
        return $"{before}\n{label}: {told.Trim()}".Trim();
    }

    public static SceneText Read(string text)
    {
        string setting = "", present = "", objects = "", action = "", line = "";
        var rest = new List<string>();
        var (before, told) = Split(text);
        foreach (var each in before.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var colon = each.IndexOf(':');
            var label = colon < 0 ? "" : each[..colon].Trim().ToLowerInvariant();
            var value = colon < 0 ? each : each[(colon + 1)..].Trim();
            if (label is "azione" or "action") action = value;
            else if (label is "frase per il pubblico" or "line for the audience") line = value;
            else
            {
                if (label is "ambientazione" or "setting") setting = value;
                if (label is "presenti" or "present") present = value;
                if (label is "oggetti" or "objects") objects = value;
                rest.Add(each);
            }
        }
        return new SceneText(setting, present, objects, action, line, string.Join('\n', rest), told);
    }

    /// <summary>The scenes of a story, in the order of the tree: those that hold no other scene.</summary>
    public static IReadOnlyList<Node> ScenesOf(WordsProject words)
    {
        var found = new List<Node>();
        void Walk(string? parent, int depth)
        {
            foreach (var node in words.Children(parent))
            {
                if (node.Kind == NodeKind.Scene && node.Id != "scenes" && words.Children(node.Id).All(c => c.Kind != NodeKind.Scene))
                    found.Add(node);
                if (depth < 32) Walk(node.Id, depth + 1);
            }
        }
        Walk(null, 0);
        return found;
    }
}

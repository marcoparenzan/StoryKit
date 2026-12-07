using System.Text.RegularExpressions;

namespace StoryPoint.Stories;

/// <summary>
/// What a scene says, read from lines such as "Presenti: …". The same lines are kept in the description of the slide,
/// so that the pictures can be placed later without the story.
/// </summary>
/// <param name="Rest">Every line but the action and the sentence for the audience.</param>
public sealed partial record SceneText(string Setting, string Present, string Objects, string Action, string Line, string Rest)
{
    public static SceneText Read(string text)
    {
        string setting = "", present = "", objects = "", action = "", line = "";
        var rest = new List<string>();
        foreach (var each in text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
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
        return new SceneText(setting, present, objects, action, line, string.Join('\n', rest));
    }

    /// <summary>The number a title starts with, as in "07 · Il silenzio".</summary>
    public static int? Number(string title) =>
        Leading().Match(title) is { Success: true } found ? int.Parse(found.Groups[1].Value) : null;

    [GeneratedRegex(@"^\s*(\d{1,3})\b")]
    private static partial Regex Leading();
}

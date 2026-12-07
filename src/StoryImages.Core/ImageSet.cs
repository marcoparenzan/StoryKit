using System.Globalization;
using System.Text;

namespace StoryImages;

/// <summary>
/// One image set: a character, or any subject drawn again and again, with the pictures that fix how it looks and the
/// poses made of it. Its files are in one folder.
/// </summary>
public sealed record ImageSet
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>The id of the item that holds this one, such as the group of a character; empty at the top.</summary>
    public string Parent { get; init; } = "";
    /// <summary>What the set is, to find it in the library: "character", "background", "object" or any other word.</summary>
    public ImmutableArray<string> Tags { get; init; } = [];
    /// <summary>The drawing technique, given with every picture.</summary>
    public string Style { get; init; } = "";
    /// <summary>What must always hold, such as "a discreet moustache".</summary>
    public string Rules { get; init; } = "";
    public int Width { get; init; } = 1024;
    public int Height { get; init; } = 1024;
    /// <summary>The poses wanted, whether a picture of them exists or not.</summary>
    public ImmutableArray<string> Poses { get; init; } = [];
    public ImmutableArray<Reference> References { get; init; } = [];
    public ImmutableArray<Picture> Pictures { get; init; } = [];
    public ImmutableArray<ChatMessage> Chat { get; init; } = [];
    /// <summary>The sprite sheets last made, and where each pose is on them.</summary>
    public SpriteSheets? Sheets { get; init; }

    public Picture? Approved(string pose) => Pictures.FirstOrDefault(p => p.Pose == pose && p.State == PictureState.Approved);
    public IEnumerable<Picture> Candidates(string pose) => Pictures.Where(p => p.Pose == pose && p.State == PictureState.Candidate);
}

/// <param name="Sheet">Path inside the folder of the set.</param>
/// <param name="Source">The picture drawn in the cell.</param>
public sealed record SpriteCell(string Pose, string Sheet, int X, int Y, string Source);

public sealed record SpriteSheets(int Width, int Height, int CellWidth, int CellHeight, ImmutableArray<SpriteCell> Cells);

public enum ReferenceRole
{
    /// <summary>Who it is: the face and what makes it recognisable.</summary>
    Identity,
    Body,
    Clothes,
    /// <summary>How it is drawn, not who is drawn.</summary>
    Style,
    Pose,
}

/// <param name="File">Path inside the folder of the set.</param>
/// <param name="Used">Whether it is sent when a picture is made.</param>
public sealed record Reference(string Id, string File, ReferenceRole Role, bool Used = true);

public enum PictureState { Candidate, Approved, Rejected, Replaced }

public sealed record Picture
{
    public required string Id { get; init; }
    public required string Pose { get; init; }
    public required string File { get; init; }
    public PictureState State { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>What was sent to make it.</summary>
    public string Prompt { get; init; } = "";
    public string? Model { get; init; }
    public DateTimeOffset Created { get; init; }
}

public sealed record ChatMessage
{
    public required string Id { get; init; }
    public bool FromUser { get; init; }
    public string Text { get; init; } = "";
    public DateTimeOffset At { get; init; }
    /// <summary>The pose being discussed, when the message is about one.</summary>
    public string? Pose { get; init; }
    /// <summary>Pictures and files attached, inside the folder of the set.</summary>
    public ImmutableArray<string> Files { get; init; } = [];
    /// <summary>Pictures that can be made; nothing is made until the person asks.</summary>
    public ImmutableArray<PictureRequest> Requests { get; init; } = [];
    /// <summary>A similar set proposed: its name and description.</summary>
    public ImmutableArray<SimilarSet> Similar { get; init; } = [];
}

/// <param name="Description">What the picture shows: the pose, the action, the objects.</param>
public sealed record PictureRequest(string Id, string Pose, string Description, int Width, int Height, bool Done = false);

public sealed record SimilarSet(string Name, string Description);

public static class Names
{
    public const int MinSide = 64;
    public const int MaxSide = 4096;

    public static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..10]}";

    /// <summary>The name of a pose or a set as part of a file name: lower case, words joined by hyphens.</summary>
    public static string Slug(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            else if (result.Length > 0 && result[^1] != '-') result.Append('-');
        }
        var slug = result.ToString().Trim('-');
        if (slug.Length > 60) slug = slug[..60].Trim('-');
        // Names Windows keeps for itself cannot name files.
        return slug.Length > 0 && !PackagePath.IsSafe(slug) ? slug + "-x" : slug;
    }

    /// <summary>Tags as they are stored: one line each, lower case, without repetitions.</summary>
    public static ImmutableArray<string> Tags(IEnumerable<string> tags) =>
        [.. tags.Select(t => Line(t).ToLowerInvariant()).Where(t => t.Length > 0).Distinct()];

    public static string Line(string text) => Clean(text).Replace('\n', ' ').Replace('\t', ' ').Trim();

    /// <summary>Text as it is stored: line feeds only, no other control characters, no unpaired surrogates.</summary>
    public static string Clean(string text)
    {
        text = text.ReplaceLineEndings("\n");
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) result.Append(c).Append(text[++i]);
            else if (!char.IsSurrogate(c) && c is not ('￾' or '￿') && (!char.IsControl(c) || c is '\n' or '\t')) result.Append(c);
        }
        return result.ToString();
    }
}

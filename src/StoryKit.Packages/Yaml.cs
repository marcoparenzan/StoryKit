using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace StoryKit.Packages;

/// <summary>A mapping to write. Keys keep their order; null values and empty lists are left out.</summary>
public sealed class Map(bool flow = false)
{
    public bool Flow { get; } = flow;
    public List<(string Key, object Value)> Entries { get; } = [];

    public Map Add(string key, object? value)
    {
        if (value is not null && value is not List<object> { Count: 0 } && value is not Map { Entries.Count: 0 }) Entries.Add((key, value));
        return this;
    }

    /// <summary>Writes the mapping even when it is empty.</summary>
    public Map AddPresent(string key, Map? value)
    {
        if (value is not null) Entries.Add((key, value));
        return this;
    }

    /// <summary>Writes the list even when it is empty.</summary>
    public Map AddPresentList(string key, List<object> value)
    {
        Entries.Add((key, value));
        return this;
    }
}

/// <summary>A short list written on one line, such as a frame.</summary>
public sealed record Inline(IReadOnlyList<object> Items);

public static partial class YamlText
{
    public const int MaxCharacters = 20_000_000;
    private const int MaxDepth = 64;

    public static string Write(Map root)
    {
        var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(writer, new EmitterSettings(bestIndent: 2, bestWidth: int.MaxValue, isCanonical: false, maxSimpleKeyLength: 1024));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        Emit(emitter, root);
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return writer.ToString();
    }

    private static void Emit(IEmitter emitter, object value)
    {
        switch (value)
        {
            case Map map:
                emitter.Emit(new MappingStart(AnchorName.Empty, TagName.Empty, true, map.Flow ? MappingStyle.Flow : MappingStyle.Block));
                foreach (var (key, item) in map.Entries) { Emit(emitter, key); Emit(emitter, item); }
                emitter.Emit(new MappingEnd());
                break;
            case Inline inline:
                emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, SequenceStyle.Flow));
                foreach (var item in inline.Items) Emit(emitter, item);
                emitter.Emit(new SequenceEnd());
                break;
            case List<object> list:
                emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, true, SequenceStyle.Block));
                foreach (var item in list) Emit(emitter, item);
                emitter.Emit(new SequenceEnd());
                break;
            case string text:
                Scalar(emitter, text, StyleFor(text));
                break;
            case bool flag:
                Scalar(emitter, flag ? "true" : "false", ScalarStyle.Plain);
                break;
            case double number:
                Scalar(emitter, number.ToString("R", CultureInfo.InvariantCulture), ScalarStyle.Plain);
                break;
            case int number:
                Scalar(emitter, number.ToString(CultureInfo.InvariantCulture), ScalarStyle.Plain);
                break;
            default:
                throw new InvalidOperationException($"Cannot write a {value.GetType().Name}.");
        }
    }

    private static void Scalar(IEmitter emitter, string text, ScalarStyle style) =>
        emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, text, style, isPlainImplicit: true, isQuotedImplicit: true));

    /// <summary>Plain only when no YAML reader could take the text for something else.</summary>
    private static ScalarStyle StyleFor(string text)
    {
        if (text.Contains('\n')) return LiteralSafe().IsMatch(text) ? ScalarStyle.Literal : ScalarStyle.DoubleQuoted;
        return PlainSafe().IsMatch(text) && !ReservedWord().IsMatch(text) ? ScalarStyle.Plain : ScalarStyle.DoubleQuoted;
    }

    [GeneratedRegex(@"\A[A-Za-z_]([A-Za-z0-9_ .\-/()]*[A-Za-z0-9_.\-/()])?\z")] private static partial Regex PlainSafe();
    [GeneratedRegex(@"\A(true|false|null|yes|no|on|off|y|n)\z", RegexOptions.IgnoreCase)] private static partial Regex ReservedWord();
    // No tabs or other controls, no trailing blanks on a line, no blank first character, at most no trailing line break.
    [GeneratedRegex(@"\A(?=\S)(?:[^\x00-\x1F\x7F\u0085  ]|(?<! )\n)*(?<=\S)\z")] private static partial Regex LiteralSafe();

    /// <summary>
    /// Parses one YAML document into a mapping. Anchors, aliases, tags and deep nesting are refused: the format does not
    /// use them and they are the usual way to make a small file expensive.
    /// </summary>
    public static YamlMappingNode Parse(string text)
    {
        if (text.Length > MaxCharacters) throw new DocumentFormatException("The document is too large.");
        var position = new Mark(0, 1, 1);
        try
        {
            var parser = new Parser(new StringReader(text));
            var depth = 0;
            var documents = 0;
            while (parser.MoveNext())
            {
                var current = parser.Current!;
                position = current.End;
                if (current is AnchorAlias || current is NodeEvent { Anchor.IsEmpty: false })
                    throw At(current.Start, "Anchors and aliases are not allowed.");
                if (current is NodeEvent { Tag.IsEmpty: false }) throw At(current.Start, "Tags are not allowed.");
                if (current is DocumentStart && ++documents > 1) throw At(current.Start, "Only one YAML document is allowed.");
                depth += current.NestingIncrease;
                if (depth > MaxDepth) throw At(current.Start, "The document is nested too deeply.");
            }
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new DocumentFormatException("The document must be a mapping.", 1, 1);
            return root;
        }
        catch (YamlException e)
        {
            throw At(e.Start, e.InnerException?.Message ?? e.Message);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            // The scanner reports some malformed input with general exceptions that carry no position.
            throw At(position, "The text is not valid YAML.");
        }
    }

    private static DocumentFormatException At(Mark mark, string message) => new(message, mark.Line, mark.Column);
}

/// <summary>Strict reading of a mapping: every key must be asked for, and <see cref="Done"/> rejects the others.</summary>
public sealed class MapReader
{
    private readonly YamlMappingNode node;
    private readonly string what;
    private readonly HashSet<string> used = new(StringComparer.Ordinal);

    public MapReader(YamlNode node, string what)
    {
        this.node = node as YamlMappingNode ?? throw Error(node, $"{what} must be a mapping.");
        this.what = what;
    }

    public YamlNode Node => node;

    public static DocumentFormatException Error(YamlNode at, string message) => new(message, at.Start.Line, at.Start.Column);
    public DocumentFormatException Fail(string message) => Error(node, message);

    public YamlNode? Optional(string key)
    {
        used.Add(key);
        return node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;
    }

    public YamlNode Required(string key) => Optional(key) ?? throw Fail($"{what} needs '{key}'.");

    public static string Text(YamlNode value, string what)
    {
        if (value is not YamlScalarNode scalar) throw Error(value, $"{what} must be a single value.");
        if (scalar.Style == ScalarStyle.Plain && scalar.Value is null or "" or "~" or "null" or "Null" or "NULL")
            throw Error(value, $"{what} has no value.");
        return scalar.Value ?? "";
    }

    public static double Number(YamlNode value, string what) =>
        double.TryParse(Text(value, what), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n : throw Error(value, $"{what} must be a number.");

    public string String(string key) => Text(Required(key), key);
    public string? OptionalString(string key) => Optional(key) is { } v ? Text(v, key) : null;
    public string String(string key, string fallback) => OptionalString(key) ?? fallback;
    public double Double(string key) => Number(Required(key), key);
    public double? OptionalDouble(string key) => Optional(key) is { } v ? Number(v, key) : null;
    public double Double(string key, double fallback) => OptionalDouble(key) ?? fallback;

    public int Int(string key, int fallback)
    {
        if (Optional(key) is not { } v) return fallback;
        var n = Number(v, key);
        return n == Math.Floor(n) && Math.Abs(n) <= int.MaxValue ? (int)n : throw Error(v, $"{key} must be a whole number.");
    }

    public int? OptionalInt(string key) => Optional(key) is null ? null : Int(key, 0);

    public bool? OptionalBool(string key) => Optional(key) is { } v
        ? Text(v, key) switch { "true" => true, "false" => false, _ => throw Error(v, $"{key} must be true or false.") }
        : null;

    public bool Bool(string key, bool fallback) => OptionalBool(key) ?? fallback;

    public T? OptionalEnum<T>(string key) where T : struct, Enum
    {
        if (Optional(key) is not { } v) return null;
        var text = Text(v, key);
        foreach (var value in Enum.GetValues<T>())
            if (string.Equals(value.ToString(), text, StringComparison.OrdinalIgnoreCase)) return value;
        var allowed = string.Join(", ", Enum.GetNames<T>().Select(n => n.ToLowerInvariant()));
        throw Error(v, $"'{text}' is not a valid {key}; use one of {allowed}.");
    }

    public T Enum_<T>(string key, T fallback) where T : struct, Enum => OptionalEnum<T>(key) ?? fallback;

    public IReadOnlyList<YamlNode> Items(string key)
    {
        if (Optional(key) is not { } value) return [];
        return value is YamlSequenceNode sequence ? [.. sequence.Children] : throw Error(value, $"{key} must be a list.");
    }

    public double[]? Numbers(string key, int count)
    {
        if (Optional(key) is not { } value) return null;
        if (value is not YamlSequenceNode sequence || sequence.Children.Count != count)
            throw Error(value, $"{key} must be a list of {count} numbers.");
        return [.. sequence.Children.Select(c => Number(c, key))];
    }

    public void Done()
    {
        foreach (var key in node.Children.Keys)
            if (key is not YamlScalarNode { Value: { } name } || !used.Contains(name))
                throw Error(key, $"{what} does not have a property '{(key as YamlScalarNode)?.Value}'.");
    }
}

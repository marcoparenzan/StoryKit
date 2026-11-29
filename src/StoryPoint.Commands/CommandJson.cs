using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using StoryPoint.Model;

namespace StoryPoint.Commands;

/// <summary>
/// Commands as JSON, so that they can cross a process boundary. Every command of this assembly and every kind of
/// visual object is known by its type name.
/// </summary>
public static class CommandJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Polymorphism } },
        MaxDepth = 128,
    };

    /// <summary>All the command types, in name order.</summary>
    public static IReadOnlyList<Type> Types { get; } =
    [
        .. typeof(ICommand).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ICommand).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal),
    ];

    private static void Polymorphism(JsonTypeInfo info)
    {
        var (property, types) = info.Type == typeof(ICommand) ? ("$command", Types)
            : info.Type == typeof(VisualObject)
                ? ("$object", (IReadOnlyList<Type>)[typeof(TextObject), typeof(ImageObject), typeof(ShapeObject), typeof(LineObject), typeof(GroupObject), typeof(CodeObject), typeof(SlideObject)])
                : ("", []);
        if (types.Count == 0) return;
        info.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = property };
        foreach (var type in types) info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type, type.Name));
    }

    public static string Write(IEnumerable<ICommand> commands) => JsonSerializer.Serialize(commands.ToList(), Options);

    /// <exception cref="JsonException">The text does not describe commands.</exception>
    public static IReadOnlyList<ICommand> Read(string json)
    {
        try
        {
            var commands = JsonSerializer.Deserialize<List<ICommand>>(json, Options);
            return commands is not null && commands.All(c => c is not null) ? commands : throw new JsonException("A command is missing.");
        }
        catch (NotSupportedException e)
        {
            throw new JsonException(e.Message, e);
        }
    }
}

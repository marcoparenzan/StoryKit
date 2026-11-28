using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.AI;

/// <summary>What the user is looking at when the message is sent.</summary>
public sealed record AssistantContext(
    string View, string? CurrentSlideId, IReadOnlyList<string> SelectedObjectIds, IReadOnlyList<string> SelectedSlideIds);

/// <summary>
/// The copy of the document the tools of one turn work on. Every change is a command, checked when it is made; nothing
/// reaches the real document until the whole turn is committed as one batch.
/// </summary>
public sealed class AssistantDraft(Story original, Func<Styles, TextObject, bool>? textOverflows = null)
{
    public const int MaxCommands = 500;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Lock gate = new();
    private readonly List<ICommand> commands = [];
    private readonly List<string> actions = [];

    public Story Original { get; } = original;
    public Story Current { get; private set; } = original;
    public ImmutableArray<ICommand> Commands { get { lock (gate) return [.. commands]; } }
    /// <summary>What was changed, in words, in order.</summary>
    public IReadOnlyList<string> Actions { get { lock (gate) return [.. actions]; } }
    /// <summary>The user asked for a PDF: the interface offers it, because only the user chooses where files go.</summary>
    public bool PdfRequested { get; set; }
    public bool PowerPointRequested { get; set; }
    /// <summary>Pictures the person is asked to draw; one for each slide at most.</summary>
    public List<PictureRequest> Pictures { get; } = [];
    /// <summary>A script or code block the person is asked to run.</summary>
    public string? RunRequested { get; set; }

    public bool? Overflows(TextObject text) => textOverflows?.Invoke(Current.Styles, text);

    /// <summary>Answers are JSON text, so that the model reads them the same way with every provider.</summary>
    public static string Reply(object value) => JsonSerializer.Serialize(value, Json);

    public static string Error(string message) => Reply(new { error = message });

    /// <summary>
    /// Applies commands to the draft, all or none. A refusal goes back to the model as an error it can act on.
    /// </summary>
    public string Change(string action, Func<Story, IEnumerable<ICommand>> build, Func<object>? result = null)
    {
        lock (gate)
        {
            try
            {
                var batch = build(Current).ToImmutableArray();
                if (commands.Count + batch.Length > MaxCommands) return Error("Too many changes in one turn. Stop and tell the user.");
                var next = new CommandBatch(action, batch, ChangeOrigin.Assistant).Apply(Current);
                if (!ReferenceEquals(next, Current))
                {
                    Current = next;
                    commands.AddRange(batch);
                    actions.Add(action);
                }
                return Reply(result?.Invoke() ?? new { ok = true });
            }
            catch (CommandException e)
            {
                return Error(e.Message);
            }
            catch (ArgumentException e)
            {
                return Error(e.Message);
            }
        }
    }
}

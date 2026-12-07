using System.Collections.Immutable;
using System.Diagnostics;
using StoryPoint.AI;

namespace StoryPoint.UI;

/// <summary>A file attached in the chat. Like the conversation, it is kept while the window is open.</summary>
public sealed record ChatFile(string Name, ImmutableArray<byte> Bytes);

/// <summary>A message shown in the chat. The history belongs to the window, not to the document.</summary>
public sealed record ChatEntry(bool FromUser, string Text)
{
    /// <summary>The changes that were applied because of this answer.</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];
    public bool Failed { get; init; }
    public ImmutableArray<ChatFile> Files { get; init; } = [];
    public bool OfferPdf { get; init; }
    public bool OfferPowerPoint { get; init; }
    /// <summary>Pictures the assistant proposes and that have not been drawn yet.</summary>
    public System.Collections.Immutable.ImmutableArray<PictureRequest> Pictures { get; init; } = [];
    /// <summary>How the last drawing of those pictures ended.</summary>
    public string? PictureReport { get; init; }
    /// <summary>A script or code block the assistant proposes to run; only the person can start it.</summary>
    public string? OfferRun { get; init; }
    /// <summary>Tokens the service counted for this answer.</summary>
    public long Tokens { get; init; }
    /// <summary>The document version right after the changes: they can be undone from the chat while it is current.</summary>
    public long? AppliedVersion { get; init; }
}

public sealed partial class EditorController
{
    private const int MessageLimit = 20_000;

    private readonly List<ChatEntry> chat = [];
    private CancellationTokenSource? asking;
    private readonly List<ChatFile> attached = [];
    /// <summary>How many files, the latest ones, go with a message.</summary>
    public const int MaxChatFiles = 6;

    /// <summary>The files that will go with the next message.</summary>
    public IReadOnlyList<ChatFile> Attached => attached;
    public bool CanAsk => !AssistantBusy && AssistantUnavailable is null && (ChatDraft.Trim().Length > 0 || attached.Count > 0);

    public void AttachToChat(string name, byte[] bytes)
    {
        name = Path.GetFileName(name);
        if (bytes.Length > Attachments.MaxBytes) Report($"'{name}' is larger than {Attachments.MaxBytes / 1024 / 1024} MB.", error: true);
        else if (Attachments.Content(name, bytes) is null)
            Report($"'{name}' cannot be read by the assistant: attach pictures, PDF, text, Word or PowerPoint files.", error: true);
        else if (attached.Count >= MaxChatFiles) Report($"At most {MaxChatFiles} files with one message.", error: true);
        else attached.Add(new ChatFile(name, [.. bytes]));
        Notify();
    }

    public void RemoveAttached(ChatFile file)
    {
        if (attached.Remove(file)) Notify();
    }

    public IReadOnlyList<ChatEntry> Chat => chat;
    public bool AssistantBusy => asking is not null;
    /// <summary>What the assistant is doing right now.</summary>
    public string? AssistantActivity { get; private set; }
    /// <summary>What it has done in the answer in progress, oldest first.</summary>
    public ImmutableArray<string> AssistantSteps { get; private set; } = [];
    /// <summary>The words of the answer that have arrived so far.</summary>
    public string AssistantDraftText { get; private set; } = "";
    /// <summary>How long the answer in progress has been going on.</summary>
    public TimeSpan AssistantElapsed => asking is null ? TimeSpan.Zero : Stopwatch.GetElapsedTime(askedAt);
    private long askedAt, progressShownAt;

    /// <summary>Raised often while an answer is written; <see cref="Changed"/> is raised only at its steps.</summary>
    public event Action? Progressed;
    public string? AssistantUnavailable => assistant is null ? "No assistant is configured." : assistant.Assistant.Unavailable;
    public string AssistantName => assistant?.Assistant.Name ?? "";

    /// <summary>Raised with the error of a failed turn, for the log of the host.</summary>
    public event Action<Exception>? AssistantFailed;

    /// <summary>
    /// Sends a message. The changes the assistant makes are applied together at the end, as one step, and only if the
    /// parts of the document they touch have not changed meanwhile.
    /// </summary>
    public async Task AskAsync(string message)
    {
        message = message.Trim();
        if ((message.Length == 0 && attached.Count == 0) || AssistantBusy || AssistantUnavailable is not null) return;
        if (message.Length == 0) message = "Look at the attached files.";
        if (message.Length > MessageLimit)
        {
            Report("The message is too long.", error: true);
            return;
        }

        var session = Session;
        var context = new AssistantContext(Mode.ToString().ToLowerInvariant(), HasSlide ? Slide.Id : null, [.. selection], [.. slideSelection]);
        var history = chat.Where(e => !e.Failed).Select(e => new ChatTurn(e.FromUser, e.Text)).ToList();
        // The model keeps nothing between messages: what was attached before goes again, the latest files first to stay.
        var files = chat.Where(e => !e.Failed).SelectMany(e => e.Files).Concat(attached).TakeLast(MaxChatFiles).ToList();
        chat.Add(new ChatEntry(true, message) { Files = [.. attached] });
        attached.Clear();
        var sent = files.Count == 0 ? message
            : $"{message}\n[Files with this message, in order: {string.Join(", ", files.Select(f => f.Name))}]";
        var contents = files.Select(f => Attachments.Content(f.Name, f.Bytes.ToArray())!).ToImmutableArray();
        using var cancellation = asking = new CancellationTokenSource();
        AssistantActivity = "Thinking";
        (AssistantSteps, AssistantDraftText, askedAt) = ([], "", Stopwatch.GetTimestamp());
        Notify();
        try
        {
            var (story, version) = (session.Story, session.Version);
            var result = await assistant!.RunAsync(story, version, context, history, sent, step =>
            {
                if (!ReferenceEquals(asking, cancellation)) return;
                // A tool takes no time: after it the model thinks again.
                AssistantSteps = AssistantSteps.Add(step);
                AssistantActivity = "Thinking";
                Notify();
            }, cancellation.Token, arrived =>
            {
                if (ReferenceEquals(asking, cancellation)) Show(arrived);
            }, contents);
            // Another document was opened meanwhile: the answer is about one that is gone.
            if (!ReferenceEquals(session, Session)) return;

            var tokens = result.InputTokens + result.OutputTokens;
            if (result.Batch is not { } batch) chat.Add(new ChatEntry(false, result.Text) { OfferPdf = result.PdfRequested, OfferRun = result.RunRequested, OfferPowerPoint = result.PowerPointRequested, Pictures = result.Pictures, Tokens = tokens });
            else
            {
                var outcome = session.Execute(batch);
                if (!outcome.Success)
                    chat.Add(new ChatEntry(false, $"Nothing was changed: the document changed while I was working. Ask again. ({outcome.Error})") { Failed = true });
                else
                {
                    Prune();
                    EditVersion++;
                    chat.Add(new ChatEntry(false, result.Text) { Actions = result.Actions, AppliedVersion = session.Version, OfferPdf = result.PdfRequested, OfferRun = result.RunRequested, OfferPowerPoint = result.PowerPointRequested, Pictures = result.Pictures, Tokens = tokens });
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (ReferenceEquals(session, Session)) chat.Add(new ChatEntry(false, "Stopped. Nothing was changed.") { Failed = true });
        }
        // A provider can fail in many ways (network, quota, refusal); none of them may end the editor.
        catch (Exception e)
        {
            AssistantFailed?.Invoke(e);
            var reason = e.Message.ReplaceLineEndings(" ");
            if (ReferenceEquals(session, Session))
                chat.Add(new ChatEntry(false, $"The assistant could not answer. Nothing was changed. {(reason.Length > 300 ? reason[..300] + "…" : reason)}") { Failed = true });
        }
        finally
        {
            if (ReferenceEquals(asking, cancellation)) asking = null;
            AssistantActivity = null;
            (AssistantSteps, AssistantDraftText) = ([], "");
            Notify();
        }
    }

    private void Show(ReplyEvent arrived)
    {
        switch (arrived)
        {
            case ReplyText text:
                AssistantDraftText += text.Added;
                AssistantActivity = "Writing the answer";
                break;
            case ReplyToolRequest request:
                var what = request.Tool == "request_pictures" ? "Writing the picture descriptions" : "Preparing a change";
                AssistantActivity = request.Characters > 0 ? $"{what} ({request.Characters:N0} characters)" : what;
                break;
        }
        // Pieces arrive many times a second: showing a few of those states is enough.
        if (Stopwatch.GetElapsedTime(progressShownAt) < TimeSpan.FromMilliseconds(150)) return;
        progressShownAt = Stopwatch.GetTimestamp();
        Progressed?.Invoke();
    }

    public void StopAssistant() => asking?.Cancel();

    /// <summary>Runs what an answer proposed: a script of the document, or a code block with a run action.</summary>
    public Task RunProposed(string id) =>
        Session.Story.Scripts.Any(s => s.Id == id) ? RunScript(id) : RunCode(id);

    public void ClearChat()
    {
        chat.Clear();
        attached.Clear();
        Notify();
    }

    /// <summary>Whether the changes of an answer are the last thing that happened to the document.</summary>
    public bool CanUndo(ChatEntry entry) => entry.AppliedVersion == Session.Version;

    // ───── requests made from other parts of the editor ─────

    private Task AskFromButton(string request) => AskAsync(request + " Reply in the language of the document.");

    public Task GenerateFromDescription() => AskFromButton(
        $"Generate the content of slide {Slide.Id} from its description: add or update objects so that the slide shows what the " +
        "description says. Keep the objects that are already there unless they contradict it.");

    public Task DescribeSlide() => AskFromButton(
        $"Write or update the description of slide {Slide.Id} from what it shows. Do not change anything else.");

    public Task SuggestMeanings() => AskFromButton(
        $"Give a meaning (role, short description, relations) to the objects of slide {Slide.Id} that lack one. " +
        "Do not change meanings already set, or anything else.");

    public Task Recompose(string slideId) => AskFromButton(
        $"The surface of slide {slideId} now has a different size and the objects were left where they were. " +
        "Rearrange and resize them so that the slide is well composed for the new proportions. Keep their content.");

    public Task WriteRule(string ruleId) => AskFromButton(
        $"Read rule {ruleId} and set its structured placements (and condition) from its instruction, keeping the instruction " +
        "and scope. Save it without applying it.");
}

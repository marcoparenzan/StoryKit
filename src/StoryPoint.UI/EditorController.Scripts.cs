using System.Security.Cryptography;
using System.Text;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Scripting;

namespace StoryPoint.UI;

/// <summary>A script waiting for the person to agree, or running.</summary>
/// <param name="Title">What is going to run, for display.</param>
/// <param name="OutputObjectId">The text box that receives what the script prints.</param>
public sealed record ScriptRun(string Title, string Language, string Source, string? OutputObjectId);

/// <summary>How a run ended.</summary>
public sealed record ScriptReport(string Title, bool Success, string Output, IReadOnlyList<string> Errors, int Changes, long? AppliedVersion)
{
    /// <summary>An animation sequence the script asked to play; it starts when the report is closed.</summary>
    public string? Play { get; init; }
}

/// <summary>
/// Running scripts. Nothing runs by itself: every run is asked for, and new code is shown and approved first. The
/// changes of a run are applied together, as one step that can be undone.
/// </summary>
public sealed partial class EditorController
{
    /// <summary>Code already approved in this window for this document.</summary>
    private readonly HashSet<string> approved = new(StringComparer.Ordinal);
    private CancellationTokenSource? scriptRunning;

    public string? ScriptsUnavailable => scripts is null ? "No script runner is configured." : scripts.Unavailable;
    public string ScriptWarning => scripts?.Warning ?? "";
    /// <summary>The run that needs approval.</summary>
    public ScriptRun? PendingRun { get; private set; }
    /// <summary>The run in progress.</summary>
    public ScriptRun? CurrentRun { get; private set; }
    public ScriptReport? LastReport { get; private set; }

    private static string Key(ScriptRun run) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(run.Language + "\0" + run.Source)));

    private string? TextOf(string resourceId) => Session.Content(resourceId) is { } bytes ? Encoding.UTF8.GetString(bytes.AsSpan()) : null;

    /// <summary>Asks to run the code block an object shows, through its run action.</summary>
    public Task RunCode(string objectId)
    {
        if (Session.Story.FindObject(objectId)?.Object is not CodeObject { Run: { } action } code)
        {
            Report("This code block has no run action. Set one in \"Edit code\".", error: true);
            return Task.CompletedTask;
        }
        if (action.Script is { } scriptId) return RunScript(scriptId, action.Output);
        var source = code.Source ?? (code.Resource is not null ? TextOf(code.Resource) : null);
        return Request(new ScriptRun("the code block", code.Language, source ?? "", action.Output));
    }

    /// <summary>Asks to run a script of the document.</summary>
    public Task RunScript(string scriptId, string? outputObjectId = null)
    {
        if (Session.Story.Scripts.FirstOrDefault(s => s.Id == scriptId) is not { } script)
        {
            Report($"There is no script '{scriptId}'.", error: true);
            return Task.CompletedTask;
        }
        var source = script.Source ?? (script.Resource is not null ? TextOf(script.Resource) : null);
        return Request(new ScriptRun($"the script \"{script.Id}\"", script.Language, source ?? "", outputObjectId));
    }

    private Task Request(ScriptRun run)
    {
        if (ScriptsUnavailable is { } reason) Report(reason, error: true);
        else if (!Languages.CanRun(run.Language)) Report($"Code in '{run.Language}' cannot be run; C# and Python can.", error: true);
        else if (CurrentRun is not null) Report("A script is already running.", error: true);
        else if (approved.Contains(Key(run))) return Run(run);
        else
        {
            PendingRun = run;
            LastReport = null;
            Notify();
        }
        return Task.CompletedTask;
    }

    /// <summary>The person agrees to run the pending script.</summary>
    public Task ApproveRun()
    {
        if (PendingRun is not { } run) return Task.CompletedTask;
        PendingRun = null;
        approved.Add(Key(run));
        return Run(run);
    }

    public void DeclineRun()
    {
        PendingRun = null;
        Notify();
    }

    public void StopScript() => scriptRunning?.Cancel();

    /// <summary>Whether something about a run has to be shown: a question, the progress or the outcome.</summary>
    public bool ShowsRun => PendingRun is not null || CurrentRun is not null || LastReport is not null;

    public void DismissReport()
    {
        var play = LastReport?.Play;
        LastReport = null;
        if (play is not null && Session.Story.Slides.FirstOrDefault(s => s.Timeline.Any(q => q.Id == play)) is { } slide)
            PlayPreview(slide.Id, play);
        else Notify();
    }

    private async Task Run(ScriptRun run)
    {
        var session = Session;
        var (story, version) = (session.Story, session.Version);
        var request = new ScriptRequest(run.Language, run.Source, "script", story)
        {
            CurrentSlideId = HasSlide ? Slide.Id : null, SelectedIds = [.. selection],
        };
        using var cancellation = scriptRunning = new CancellationTokenSource();
        (CurrentRun, LastReport) = (run, null);
        Notify();
        try
        {
            var result = await scripts!.RunAsync(request, cancellation.Token);
            if (!ReferenceEquals(session, Session)) return;
            if (!result.Success)
            {
                LastReport = new ScriptReport(run.Title, false, result.Output, result.Errors, 0, null);
                return;
            }

            var commands = result.Commands;
            // The result goes into the document only where the run action says so.
            if (run.OutputObjectId is { } target && session.Story.FindObject(target)?.Object is TextObject old)
            {
                var printed = new string([.. result.Output.TrimEnd().Where(c => !char.IsControl(c) || c is '\n' or '\t')]);
                var style = old.Body.Paragraphs.FirstOrDefault() ?? new Paragraph();
                var props = style.Runs.FirstOrDefault()?.Props ?? TextProps.None;
                var body = RichText.Plain(printed);
                commands = commands.Add(new SetText(target, new RichText
                {
                    Paragraphs = [.. body.Paragraphs.Select(p => style with { Runs = [.. p.Runs.Select(r => r with { Props = props })] })],
                }));
            }

            long? applied = null;
            if (!commands.IsEmpty)
            {
                var before = session.Version;
                var outcome = session.Execute(new CommandBatch("Script: " + run.Title, commands, ChangeOrigin.Script, version));
                if (!outcome.Success)
                {
                    LastReport = new ScriptReport(run.Title, false, result.Output, [$"Nothing was changed: {outcome.Error}"], 0, null);
                    return;
                }
                if (session.Version != before) applied = session.Version;
                Prune();
                EditVersion++;
            }
            LastReport = new ScriptReport(run.Title, true, result.Output, [], commands.Length, applied)
            {
                Play = result.Played.Count > 0 ? result.Played[0] : null,
            };
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(session, Session))
                LastReport = new ScriptReport(run.Title, false, "", ["Stopped. Nothing was changed."], 0, null);
        }
        // Starting a process can fail in ways the runner does not report; none of them may end the editor.
        catch (Exception e)
        {
            if (ReferenceEquals(session, Session)) LastReport = new ScriptReport(run.Title, false, "", [e.Message], 0, null);
        }
        finally
        {
            if (ReferenceEquals(scriptRunning, cancellation)) (scriptRunning, CurrentRun) = (null, null);
            Notify();
        }
    }

    // ───── editing ─────

    public bool SaveScript(Script script) => Execute("Save script", new PutScript(script));
    public bool DeleteScript(string id) => Execute("Delete script", new DeleteScript(id));
}

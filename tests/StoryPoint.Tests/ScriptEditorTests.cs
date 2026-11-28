using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Scripting;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>Stands for the worker process: it answers with what the test prepared.</summary>
internal sealed class FakeRunner : IScriptRunner
{
    public List<ScriptRequest> Requests { get; } = [];
    public Func<ScriptRequest, CancellationToken, Task<ScriptResult>> Answer { get; set; } =
        (_, _) => Task.FromResult(new ScriptResult(true, "ok\n", [], [new SetDocumentTitle("From script")]));

    public string? Unavailable { get; set; }
    public string Warning => "Careful.";

    public Task<ScriptResult> RunAsync(ScriptRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Answer(request, cancellationToken);
    }
}

/// <summary>How the editor asks, runs and applies. The script itself runs elsewhere.</summary>
public class ScriptEditorTests
{
    private readonly FakeRunner runner = new();

    private EditorController Sample(IScriptRunner? scripts = null)
    {
        var editor = new EditorController(new Workspace(TestData.NewTemporaryFolder()), scripts: scripts ?? runner);
        TestData.OpenSample(editor);
        return editor;
    }

    private static string Text(EditorController editor, string id) =>
        ((TextObject)editor.Session.Story.FindObject(id)!.Value.Object).Body.PlainText;

    [Fact]
    public async Task Opening_a_document_runs_nothing_and_new_code_needs_approval()
    {
        var editor = Sample();
        Assert.Empty(runner.Requests);
        Assert.False(editor.ShowsRun);

        await editor.RunScript("scr-total");

        Assert.Empty(runner.Requests);
        Assert.Contains("prices.Sum()", editor.PendingRun!.Source);
        editor.DeclineRun();
        Assert.False(editor.ShowsRun);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task Approved_changes_are_one_step_and_the_same_code_is_not_asked_again()
    {
        var editor = Sample();
        var before = editor.Session.Story;
        await editor.RunScript("scr-total");

        await editor.ApproveRun();

        Assert.Equal("From script", editor.Session.Story.Metadata.Title);
        Assert.True(editor.LastReport!.Success);
        Assert.Equal(editor.Session.Version, editor.LastReport.AppliedVersion);
        editor.Undo();
        Assert.Same(before, editor.Session.Story);

        editor.DismissReport();
        await editor.RunScript("scr-total");
        Assert.Null(editor.PendingRun);
        Assert.Equal(2, runner.Requests.Count);

        editor.DismissReport();
        Assert.True(editor.SaveScript(new Script { Id = "scr-total", Language = "csharp", Source = "other" }));
        await editor.RunScript("scr-total");
        Assert.Equal("other", editor.PendingRun!.Source);
    }

    [Fact]
    public async Task What_a_code_block_prints_goes_into_its_output_box()
    {
        var editor = Sample();
        runner.Answer = (_, _) => Task.FromResult(new ScriptResult(true, "42\n", [], []));

        await editor.RunCode("obj-code");
        await editor.ApproveRun();

        Assert.Equal("42", Text(editor, "obj-output"));
        Assert.Equal(1, editor.LastReport!.Changes);
        editor.Undo();
        Assert.StartsWith("Result appears", Text(editor, "obj-output"));
    }

    [Fact]
    public async Task A_failed_run_changes_nothing()
    {
        var editor = Sample();
        var before = editor.Session.Story;
        runner.Answer = (_, _) => Task.FromResult(new ScriptResult(false, "half\n", ["broke"], []));

        await editor.RunCode("obj-code");
        await editor.ApproveRun();

        Assert.False(editor.LastReport!.Success);
        Assert.Equal(["broke"], editor.LastReport.Errors);
        Assert.Same(before, editor.Session.Story);
    }

    [Fact]
    public async Task Changes_based_on_an_old_document_are_refused()
    {
        var editor = Sample();
        var done = new TaskCompletionSource<ScriptResult>();
        runner.Answer = (_, _) => done.Task;
        await editor.RunScript("scr-total");
        var running = editor.ApproveRun();
        Assert.NotNull(editor.CurrentRun);

        editor.Execute("Title", new SetDocumentTitle("Typed meanwhile"));
        done.SetResult(new ScriptResult(true, "", [], [new SetDocumentTitle("From script")]));
        await running;

        Assert.Equal("Typed meanwhile", editor.Session.Story.Metadata.Title);
        Assert.False(editor.LastReport!.Success);
    }

    [Fact]
    public async Task Stopping_and_opening_another_document_discard_the_run()
    {
        var editor = Sample();
        runner.Answer = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("not reached");
        };
        await editor.RunScript("scr-total");
        var running = editor.ApproveRun();
        editor.StopScript();
        await running;
        Assert.Contains("Stopped", editor.LastReport!.Errors[0]);

        editor.DismissReport();
        running = editor.RunScript("scr-total");
        editor.NewDocument();
        await running;
        Assert.False(editor.ShowsRun);
    }

    [Fact]
    public async Task What_cannot_run_is_explained()
    {
        var editor = Sample();
        editor.SaveScript(new Script { Id = "old", Language = "cobol", Source = "x" });

        await editor.RunScript("old");
        Assert.Contains("cannot be run", editor.Message);
        await editor.RunCode("obj-title");
        Assert.True(editor.MessageIsError);
        runner.Unavailable = "No worker.";
        await editor.RunScript("scr-total");
        Assert.Equal("No worker.", editor.Message);
        Assert.False(editor.ShowsRun);

        var none = new EditorController(new Workspace(TestData.NewTemporaryFolder()));
        Assert.NotNull(none.ScriptsUnavailable);
    }

    [Fact]
    public async Task An_animation_asked_by_a_script_plays_after_the_report()
    {
        var editor = Sample();
        runner.Answer = (_, _) => Task.FromResult(new ScriptResult(true, "", [], []) { Played = ["seq-enter"] });
        await editor.RunScript("scr-total");
        await editor.ApproveRun();
        Assert.False(editor.IsPreviewing);

        editor.DismissReport();

        Assert.True(editor.IsPreviewing);
    }

    [Fact]
    public async Task The_sample_code_block_runs_in_a_real_worker()
    {
        var editor = Sample(new ProcessScriptRunner(Path.Combine(AppContext.BaseDirectory, "StoryPoint.ScriptWorker.dll")));

        await editor.RunCode("obj-code");
        await editor.ApproveRun();

        Assert.True(editor.LastReport!.Success, string.Join(" ", editor.LastReport.Errors));
        Assert.Equal("42", Text(editor, "obj-output"));
    }

    [Fact]
    public void The_description_of_the_script_model_names_every_member()
    {
        var members = new[] { typeof(StoryApi), typeof(SlideApi), typeof(ObjectApi) }
            .SelectMany(t => t.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(m => m is System.Reflection.PropertyInfo or System.Reflection.MethodInfo { IsSpecialName: false })
            .Select(m => m.Name).Distinct();

        Assert.All(members, name => Assert.Matches($@"\b{name}\b", ScriptApiHelp.Text));
    }
}

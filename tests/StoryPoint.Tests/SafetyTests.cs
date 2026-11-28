using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.UI;

namespace StoryPoint.Tests;

public class SafetyTests
{
    private sealed class Setup
    {
        public Workspace Workspace { get; } = new(TestData.NewTemporaryFolder());
        public DocumentLocks Locks { get; } = new();
        public RecoveryStore Store { get; } = new(TestData.NewTemporaryFolder());
        public EditorController Editor() => new(Workspace, Locks, Store);
    }

    private static void Change(EditorController editor, string title) =>
        Assert.True(editor.Execute("title", new SetDocumentTitle(title)));

    [Theory]
    [InlineData(PackageKind.Folder)]
    [InlineData(PackageKind.Zip)]
    public void A_document_changed_on_disk_is_not_overwritten_silently(PackageKind kind)
    {
        var path = Path.Combine(TestData.NewTemporaryFolder(), kind == PackageKind.Zip ? "d.storypoint" : "d");
        var first = DocumentSession.New();
        first.Save(path, kind);
        var second = DocumentSession.Open(path);
        first.Execute(CommandBatch.Of("a", new SetDocumentTitle("first")));
        second.Execute(CommandBatch.Of("b", new SetDocumentTitle("second")));
        second.Save(path, kind);

        Assert.Throws<DocumentChangedException>(() => first.Save(path, kind));
        Assert.True(first.IsDirty);
        Assert.Equal("second", DocumentSession.Open(path).Story.Metadata.Title);

        first.Save(path, kind, overwrite: true);
        Assert.Equal("first", DocumentSession.Open(path).Story.Metadata.Title);
        // Having written it, the session may save again without asking.
        first.Execute(CommandBatch.Of("c", new SetDocumentTitle("again")));
        first.Save(path, kind);
    }

    [Fact]
    public void Only_one_editor_may_save_a_document()
    {
        var setup = new Setup();
        using var first = setup.Editor();
        using var second = setup.Editor();
        Change(first, "one");
        Assert.True(first.Save("doc", PackageKind.Folder));

        Assert.True(second.Open("doc", PackageKind.Folder));
        Assert.True(second.OpenElsewhere);
        Change(second, "two");
        Assert.False(second.Save());
        Assert.Contains("another window", second.Message);
        // Saving under the same name through another route is refused too.
        Assert.False(second.Save("DOC", PackageKind.Folder, overwrite: true));
        Assert.True(second.Save("copy", PackageKind.Folder));
        Assert.False(second.OpenElsewhere);
    }

    [Fact]
    public void The_document_is_free_again_when_the_other_editor_leaves_it()
    {
        var setup = new Setup();
        var first = setup.Editor();
        Assert.True(first.Save("doc", PackageKind.Zip));
        using var second = setup.Editor();
        Assert.True(second.Open("doc.storypoint", PackageKind.Zip));
        Assert.True(second.OpenElsewhere);

        first.NewDocument();
        Change(second, "mine now");

        Assert.True(second.Save());
        first.Dispose();
    }

    [Fact]
    public void Unsaved_work_survives_the_end_of_the_editor()
    {
        var setup = new Setup();
        var first = setup.Editor();
        Assert.True(first.Save("doc", PackageKind.Folder));
        Change(first, "not saved");
        first.InsertText();
        first.Dispose();

        using var second = setup.Editor();
        var entry = Assert.Single(second.Recoverable());
        Assert.Equal("not saved", entry.Title);
        Assert.Equal("doc", entry.DocumentName);

        Assert.True(second.Restore(entry.Id), second.Message);
        Assert.Equal("not saved", second.Session.Story.Metadata.Title);
        Assert.Single(second.Slide.Objects);
        Assert.True(second.Session.IsDirty);
        Assert.Empty(second.Recoverable());

        Assert.True(second.Save(), second.Message);
        second.Dispose();
        using var third = setup.Editor();
        Assert.Empty(third.Recoverable());
    }

    [Fact]
    public void A_copy_in_use_is_not_offered_to_another_editor()
    {
        var setup = new Setup();
        using var first = setup.Editor();
        Change(first, "working");
        first.SaveRecoveryNow();

        using var second = setup.Editor();

        Assert.Empty(second.Recoverable());
        Assert.Single(Directory.GetFiles(setup.Store.Folder, "*.storypoint"));
    }

    [Fact]
    public void Recovering_over_a_document_changed_meanwhile_asks_before_overwriting()
    {
        var setup = new Setup();
        var first = setup.Editor();
        Assert.True(first.Save("doc", PackageKind.Folder));
        Change(first, "unsaved");
        first.Dispose();
        using (var other = setup.Editor())
        {
            Assert.True(other.Open("doc", PackageKind.Folder));
            Change(other, "saved by someone else");
            Assert.True(other.Save());
        }

        using var second = setup.Editor();
        Assert.True(second.Restore(second.Recoverable().Single().Id));

        Assert.False(second.Save());
        Assert.True(second.ChangedOnDisk);
        Assert.True(second.Save(overwrite: true));
    }

    [Fact]
    public void Saving_or_abandoning_removes_the_copy()
    {
        var setup = new Setup();
        using var editor = setup.Editor();
        Change(editor, "a");
        editor.SaveRecoveryNow();
        Assert.Single(Directory.GetFiles(setup.Store.Folder, "*.json"));

        Assert.True(editor.Save("doc", PackageKind.Folder));
        Assert.Empty(Directory.GetFiles(setup.Store.Folder, "*.json"));

        Change(editor, "b");
        editor.SaveRecoveryNow();
        editor.NewDocument();
        Assert.Empty(Directory.GetFiles(setup.Store.Folder, "*.json"));
    }

    [Fact]
    public async Task A_change_is_copied_after_a_short_delay()
    {
        var store = new RecoveryStore(TestData.NewTemporaryFolder());
        var session = DocumentSession.New();
        using var tracker = new RecoveryTracker(store, TimeSpan.FromMilliseconds(50));
        tracker.Track(session, () => null);

        session.Execute(CommandBatch.Of("a", new SetDocumentTitle("copied")));

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Directory.GetFiles(store.Folder, "*.json").Length == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Single(Directory.GetFiles(store.Folder, "*.json"));
        Assert.Null(tracker.Error);
    }

    [Fact]
    public void A_damaged_copy_is_ignored()
    {
        var setup = new Setup();
        Directory.CreateDirectory(setup.Store.Folder);
        var id = new string('a', 32);
        File.WriteAllText(Path.Combine(setup.Store.Folder, id + ".json"), "not json");
        File.WriteAllText(Path.Combine(setup.Store.Folder, id + ".storypoint"), "not a zip");

        using var editor = setup.Editor();

        Assert.Empty(editor.Recoverable());
        Assert.False(editor.Restore(id));
        Assert.True(editor.MessageIsError);
    }
}

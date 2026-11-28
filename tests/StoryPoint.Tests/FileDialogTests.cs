using StoryPoint.Application;
using StoryPoint.Format;
using StoryPoint.UI;

namespace StoryPoint.Tests;

/// <summary>Opening, saving and exporting at places chosen with the dialogs of the system.</summary>
public class FileDialogTests
{
    private sealed class Chosen(Func<string?> answer) : IFileDialogs
    {
        public (string Folder, string Name, FileType Type)? Asked { get; private set; }

        public Task<string?> SaveFile(string folder, string suggestedName, FileType type)
        {
            Asked = (folder, suggestedName, type);
            return Task.FromResult(answer());
        }

        public Task<string?> OpenDocument(string folder) => Task.FromResult(answer());
        public Task<string?> Folder(string folder) => Task.FromResult(answer());
    }

    private static EditorController Editor(DocumentLocks? locks = null) => new(new Workspace(TestData.NewTemporaryFolder()), locks);

    [Fact]
    public void A_document_is_saved_anywhere_and_saved_there_again()
    {
        var editor = Editor();
        var file = Path.Combine(TestData.NewTemporaryFolder(), "my story.storypoint");

        Assert.True(editor.SaveTo(file, PackageKind.Zip, overwrite: true), editor.Message);

        Assert.Equal("my story.storypoint", editor.DocumentName);
        Assert.Equal(file, editor.Session.Location);
        Assert.Contains(file, editor.Message);
        editor.AddSlide();
        Assert.True(editor.Save(), editor.Message);
        Assert.Equal(2, DocumentSession.Open(file).Story.Slides.Count());
        Assert.False(Directory.EnumerateFileSystemEntries(editor.Workspace.Root).Any());
    }

    [Fact]
    public void Files_folders_and_main_files_are_opened()
    {
        var editor = Editor();
        var folder = Path.Combine(TestData.NewTemporaryFolder(), "tale");
        var file = folder + ".storypoint";
        Assert.True(editor.SaveTo(file, PackageKind.Zip), editor.Message);
        Assert.True(editor.SaveTo(folder, PackageKind.Folder), editor.Message);

        foreach (var (chosen, name, kind) in new[]
        {
            (file, "tale.storypoint", PackageKind.Zip),
            (folder, "tale", PackageKind.Folder),
            (Path.Combine(folder, StoryYaml.FileName), "tale", PackageKind.Folder),
        })
        {
            var other = Editor();
            Assert.True(other.OpenPath(chosen), other.Message);
            Assert.Equal((name, kind), (other.DocumentName, other.Session.Kind));
            Assert.True(other.Save(), other.Message);
        }
    }

    [Fact]
    public void Other_files_are_refused_and_the_document_stays()
    {
        var editor = Editor();
        var folder = TestData.NewTemporaryFolder();
        var yaml = Path.Combine(folder, "other.yaml");
        File.WriteAllText(yaml, "a: 1");
        var before = editor.Session;

        Assert.False(editor.OpenPath(yaml));
        Assert.Contains(StoryYaml.FileName, editor.Message);
        Assert.False(editor.OpenPath(Path.Combine(folder, "missing.storypoint")));
        Assert.Same(before, editor.Session);
    }

    [Fact]
    public void A_folder_with_other_files_is_not_written_and_one_with_a_document_is_noticed()
    {
        var editor = Editor();
        var busy = TestData.NewTemporaryFolder();
        File.WriteAllText(Path.Combine(busy, "mine.txt"), "mine");
        var taken = Path.Combine(TestData.NewTemporaryFolder(), "taken");

        Assert.False(editor.SaveTo(busy, PackageKind.Folder));
        Assert.Contains("not empty", editor.Message);
        Assert.False(editor.HoldsAnotherDocument(busy));
        Assert.True(Editor().SaveTo(taken, PackageKind.Folder));
        Assert.True(editor.HoldsAnotherDocument(taken));
        Assert.True(editor.SaveTo(taken, PackageKind.Folder));
        Assert.False(editor.HoldsAnotherDocument(taken));
    }

    [Fact]
    public void A_document_open_in_another_window_is_not_replaced()
    {
        var locks = new DocumentLocks();
        var (first, second) = (Editor(locks), Editor(locks));
        var file = Path.Combine(TestData.NewTemporaryFolder(), "doc.storypoint");
        Assert.True(first.SaveTo(file, PackageKind.Zip));

        Assert.False(second.SaveTo(file, PackageKind.Zip, overwrite: true));
        Assert.Contains("another window", second.Message);
    }

    [Fact]
    public void Dialogs_start_beside_the_document_and_propose_its_name()
    {
        var editor = Editor();
        Assert.Equal(editor.Workspace.Root, editor.StartFolder());
        Assert.Equal("Untitled.storypoint", editor.SuggestedFileName());

        var folder = TestData.NewTemporaryFolder();
        Assert.True(editor.SaveTo(Path.Combine(folder, "tale"), PackageKind.Folder));

        Assert.Equal(folder, editor.StartFolder());
        Assert.Equal("tale.storypoint", editor.SuggestedFileName());
    }

    [Fact]
    public void A_name_in_the_workspace_shows_where_it_leads()
    {
        var editor = Editor();

        Assert.Equal(Path.Combine(editor.Workspace.Root, "tale.storypoint"), editor.PlaceOf("tale", PackageKind.Zip));
        Assert.Null(editor.PlaceOf("../tale", PackageKind.Zip));
    }

    [Fact]
    public async Task An_export_goes_to_the_chosen_file()
    {
        var editor = Editor();
        var file = Path.Combine(TestData.NewTemporaryFolder(), "out.pdf");
        var dialogs = new Chosen(() => file);

        await editor.SaveExport(dialogs, [1, 2, 3], FileType.Pdf);

        Assert.Equal((editor.Workspace.Root, "Untitled.pdf", FileType.Pdf), dialogs.Asked);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        Assert.Contains(file, editor.Message);
    }

    [Fact]
    public async Task Giving_up_writes_nothing_and_a_dialog_that_cannot_open_is_reported()
    {
        var editor = Editor();

        await editor.SaveExport(new Chosen(() => null), [1], FileType.Pdf);
        Assert.False(editor.MessageIsError);
        Assert.False(Directory.EnumerateFiles(editor.Workspace.Root).Any());

        await editor.SaveExport(new Chosen(() => throw new IOException("No window.")), [1], FileType.Pdf);
        Assert.Equal(("No window.", true), (editor.Message, editor.MessageIsError));
    }
}

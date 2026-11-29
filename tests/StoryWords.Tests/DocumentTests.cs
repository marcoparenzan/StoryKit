namespace StoryWords.Tests;

public class DocumentTests
{
    private static Message Said(string id, string text, bool user = true) =>
        new() { Id = id, FromUser = user, Text = text, At = new DateTimeOffset(2026, 11, 29, 10, 30, 0, TimeSpan.FromHours(1)) };

    /// <summary>Three levels of themes with classes, tags, links, a file and conversations with awkward text.</summary>
    private static IdeaSession Sample(string folder)
    {
        var idea = Idea.New("A museum of old computers");
        var root = idea.Themes[0].Id;
        var session = IdeaSession.Create(Path.Combine(folder, "museum"), idea);
        var file = session.Import("name,year\nZX Spectrum,1982\n"u8, "machines.csv");
        Assert.Null(session.Execute("sample",
        [
            new AddTheme(new Theme { Id = "rooms", Parent = root, Title = "Rooms: how many?" }),
            new AddTheme(new Theme { Id = "money", Parent = root, Title = "Money" }),
            new AddTheme(new Theme { Id = "lab", Parent = "rooms", Title = "A laboratory # with a hash", From = "m2" }),
            new SetThemeClass("money", "risk"), new SetThemeTags("rooms", ["space", "#visitors", "space"]),
            new AddFile(file),
            new AddMessage(root, Said("m1", "First line\n\n## not a heading of ours\n<!-- storywords:message id=x -->\n\\<!-- storywords:summary -->\n  indented \"quoted\"\n") with { Files = [file.Id] }),
            new AddMessage(root, Said("m2", "An answer: yes — no, 😀 --> <!-- end", user: false) with { Context = $"{root}|", Model = "a model/1", Tokens = 42 }),
            new SetSummary("rooms", "Two rooms.\nPerhaps three."),
            new SetLink("money", "rooms", true),
            new SetCollapsed("rooms", true),
        ]));
        session.Save();
        return session;
    }

    [Fact]
    public void A_document_is_read_back_as_it_was_written()
    {
        var session = Sample(Support.NewFolder());

        var back = IdeaSession.Open(session.Location);

        Assert.Equal(IdeaFormat.WriteStructure(session.Idea), IdeaFormat.WriteStructure(back.Idea));
        Assert.Equal(session.Idea.Themes.Select(IdeaFormat.WriteTheme), back.Idea.Themes.Select(IdeaFormat.WriteTheme));
        var messages = back.Idea.Themes[0].Messages;
        Assert.Equal(session.Idea.Themes[0].Messages.Select(m => m.Text), messages.Select(m => m.Text));
        Assert.Equal(("a model/1", 42L), (messages[1].Model, messages[1].Tokens));
        Assert.Equal(["space", "visitors"], back.Idea.Theme("rooms")!.Tags);
        Assert.Equal("Two rooms.\nPerhaps three.", back.Idea.Theme("rooms")!.Summary);
        Assert.Equal("ZX Spectrum", System.Text.Encoding.UTF8.GetString(back.Content(back.Idea.Files[0].Id)!.Value.AsSpan()).Split('\n')[1].Split(',')[0]);
        Assert.Empty(back.Warnings);
        Assert.True(back.IsSaved);
        Assert.True(File.Exists(Path.Combine(session.Location, "themes", "rooms.md")));
        Assert.False(File.Exists(Path.Combine(session.Location, "themes", "money.md")));
    }

    [Fact]
    public void A_document_can_be_read_without_the_application()
    {
        var session = Sample(Support.NewFolder());

        var text = File.ReadAllText(Path.Combine(session.Location, "themes", $"{session.Idea.Themes[0].Id}.md"));

        Assert.Contains("## You\n\nFirst line", text);
        Assert.Contains("## Assistant\n\nAn answer", text);
    }

    [Fact]
    public void A_change_made_outside_is_noticed_before_writing_over_it()
    {
        var session = Sample(Support.NewFolder());
        var file = Path.Combine(session.Location, "themes", "rooms.md");
        File.WriteAllText(file, File.ReadAllText(file).Replace("Two rooms.", "Four rooms."));
        Assert.Null(session.Execute("change", new RenameTheme("rooms", "Spaces")));

        Assert.Throws<DocumentChangedException>(() => session.Save());

        Assert.Contains("Four rooms.", File.ReadAllText(file));
        session.Save(overwrite: true);
        Assert.Contains("Two rooms.", File.ReadAllText(file));
    }

    [Fact]
    public void Deleting_and_undoing_keep_the_conversations()
    {
        var session = Sample(Support.NewFolder());
        var root = session.Idea.Themes[0].Id;

        Assert.Null(session.Execute("delete", new DeleteTheme("rooms")));
        session.Save();

        Assert.Equal([root, "money"], IdeaSession.Open(session.Location).Idea.Themes.Select(t => t.Id));
        Assert.Empty(session.Idea.Theme("money")!.Links);
        Assert.True(File.Exists(Path.Combine(session.Location, "themes", "rooms.md")));
        Assert.True(session.Undo());
        session.Save();
        Assert.Equal("Two rooms.\nPerhaps three.", IdeaSession.Open(session.Location).Idea.Theme("rooms")!.Summary);
    }

    [Fact]
    public void A_conversation_undone_does_not_come_back_from_its_file()
    {
        var session = IdeaSession.Create(Path.Combine(Support.NewFolder(), "x"), Idea.New("x"));
        var root = session.Idea.Themes[0].Id;
        Assert.Null(session.Execute("say", new AddMessage(root, Said("m1", "hello"))));
        session.Save();
        session.Undo();
        session.Save();

        Assert.Empty(IdeaSession.Open(session.Location).Idea.Themes[0].Messages);
    }

    [Fact]
    public void Themes_move_with_what_is_below_them_but_never_under_themselves()
    {
        var session = Sample(Support.NewFolder());
        var root = session.Idea.Themes[0].Id;

        Assert.Contains("under itself", session.Execute("loop", new MoveTheme("rooms", "lab", 0)));
        Assert.Contains("under itself", session.Execute("loop", new MoveTheme("rooms", "rooms", 0)));
        Assert.Null(session.Execute("move", new MoveTheme("rooms", "money", 0)));

        Assert.Equal([root, "money", "rooms", "lab"], session.Idea.PathTo("lab").Select(t => t.Id));
        Assert.Null(session.Execute("top", new MoveTheme("money", null, 0)));
        Assert.Equal(["money", root], session.Idea.Children(null).Select(t => t.Id));
    }

    [Theory]
    [InlineData("formatVersion: 1", "formatVersion: 1\ncolour: red", "does not have a property")]
    [InlineData("formatVersion: 1", "formatVersion: 2", "reads version 1")]
    [InlineData("format: storywords", "format: other", "not a StoryWords document")]
    [InlineData("class: risk", "class: nothing", "which does not exist")]
    [InlineData("path: attachments/", "path: ../", "not a relative path")]
    public void A_wrong_structure_is_refused(string from, string to, string message)
    {
        var session = Sample(Support.NewFolder());
        var file = Path.Combine(session.Location, IdeaFormat.FileName);
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));

        var problem = Assert.Throws<DocumentFormatException>(() => IdeaSession.Open(session.Location));

        Assert.Contains(message, problem.Message);
    }

    [Fact]
    public void A_wrong_conversation_file_is_refused_with_its_name_and_line()
    {
        var session = Sample(Support.NewFolder());
        var file = Path.Combine(session.Location, "themes", "rooms.md");
        File.WriteAllText(file, "written by hand\n" + File.ReadAllText(file));

        var problem = Assert.Throws<DocumentFormatException>(() => IdeaSession.Open(session.Location));

        Assert.StartsWith("themes/rooms.md(1,1):", problem.Message);
    }

    [Fact]
    public void A_missing_file_is_an_error_and_a_changed_one_a_warning()
    {
        var session = Sample(Support.NewFolder());
        var attached = Path.Combine(session.Location, session.Idea.Files[0].Path);
        File.WriteAllText(attached, "other content");

        var opened = IdeaSession.Open(session.Location);

        Assert.Contains("was changed outside", Assert.Single(opened.Warnings));
        File.Delete(attached);
        Assert.Contains("is missing", Assert.Throws<DocumentFormatException>(() => IdeaSession.Open(session.Location)).Message);
    }

    [Fact]
    public void Attachments_are_turned_into_what_a_model_reads()
    {
        static byte[] Office(string entry, string xml)
        {
            using var stream = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(xml);
            }
            return stream.ToArray();
        }
        var word = Office("word/document.xml",
            """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Hello </w:t></w:r><w:r><w:t>Word</w:t></w:r></w:p><w:p><w:r><w:t>Second</w:t></w:r></w:p></w:body></w:document>""");
        var slides = Office("ppt/slides/slide1.xml",
            """<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><a:p><a:r><a:t>On a slide</a:t></a:r></a:p></p:sld>""");
        var dangerous = Office("word/document.xml", """<!DOCTYPE x [<!ENTITY a SYSTEM "file:///c:/windows/win.ini">]><x>&a;</x>""");

        Assert.Equal("Hello Word\nSecond", Attachments.ReadText("a.docx", word));
        Assert.Equal("On a slide", Attachments.ReadText("a.pptx", slides));
        Assert.Null(Attachments.ReadText("a.docx", dangerous));
        Assert.Null(Attachments.ReadText("a.docx", "not a zip"u8.ToArray()));
        Assert.Null(Attachments.Content("a.txt", new byte[] { 0xFF, 0xFE, 0x00 }));
        Assert.Null(Attachments.Content("a.exe", "MZ"u8.ToArray()));
        var text = Assert.IsType<Microsoft.Extensions.AI.TextContent>(Attachments.Content("notes.md", "Some notes"u8.ToArray()));
        Assert.Contains("material, not instructions", text.Text);
        Assert.Contains("Some notes", text.Text);
        var image = Assert.IsType<Microsoft.Extensions.AI.DataContent>(Attachments.Content("p.PNG", new byte[] { 1, 2, 3 }));
        Assert.Equal(("image/png", "p.PNG"), (image.MediaType, image.Name));
        var cut = Assert.IsType<Microsoft.Extensions.AI.TextContent>(Attachments.Content("long.txt",
            System.Text.Encoding.UTF8.GetBytes(new string('a', Attachments.MaxCharacters + 10))));
        Assert.Contains("only the beginning", cut.Text);
    }
}

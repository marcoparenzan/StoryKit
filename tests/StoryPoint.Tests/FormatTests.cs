using System.IO.Compression;
using StoryPoint.Format;
using StoryPoint.Model;
using YamlDotNet.RepresentationModel;

namespace StoryPoint.Tests;

public class FormatTests
{
    private static LoadedPackage Sample() => PackageStore.Load(TestData.SampleFolder);

    [Fact]
    public void Sample_loads_without_warnings()
    {
        var loaded = Sample();
        Assert.Empty(loaded.Warnings);
        Assert.False(loaded.Changed);
        Assert.Equal(2, loaded.Package.Story.Slides.Count());
        Assert.Equal(9, loaded.Package.Story.Slides.SelectMany(s => s.Objects.Flatten()).Count());
    }

    [Fact]
    public void Folder_zip_folder_keeps_the_document_and_every_file()
    {
        var temp = TestData.NewTemporaryFolder();
        var sample = Sample().Package;
        var original = sample with { Files = sample.Files.Add("extra/unlisted.bin", [1, 2, 3]) };

        var zip = Path.Combine(temp, "copy" + PackageStore.ZipExtension);
        PackageStore.Save(original, zip, PackageKind.Zip);
        var fromZip = PackageStore.Load(zip);
        var folder = Path.Combine(temp, "back");
        PackageStore.Save(fromZip.Package, folder, PackageKind.Folder);
        var fromFolder = PackageStore.Load(folder);

        foreach (var loaded in new[] { fromZip, fromFolder })
        {
            Assert.Empty(loaded.Warnings);
            Assert.Equal(StoryYaml.Write(original.Story), StoryYaml.Write(loaded.Package.Story));
            Assert.Equal(original.Files.Keys.Order(), loaded.Package.Files.Keys.Order());
            foreach (var (name, bytes) in original.Files) Assert.Equal(bytes.ToArray(), loaded.Package.Files[name].ToArray());
        }
    }

    [Fact]
    public void Writing_twice_gives_the_same_text()
    {
        var first = StoryYaml.Write(Sample().Package.Story);
        Assert.Equal(first, StoryYaml.Write(StoryYaml.Read(first).Story));
    }

    public static TheoryData<string> AwkwardTexts() =>
    [
        "", " ", "  leading", "trailing  ", "true", "null", "~", "123", "1e5", "-", "- item", "key: value", "#not a comment",
        "'single'", "\"double\"", "back\\slash", "{flow}", "[list]", "&anchor", "*alias", "!tag", "%directive", "@at", "`tick`",
        "line\nbreak", "two\n\nbreaks", "ends with break\n", "ends with breaks\n\n\n", "\nstarts with break", "tab\there",
        "\tleading tab\nsecond", "indented\n    more\nback", "  indented first\nsecond", "trailing space \nsecond",
        "a\n   \nb", "emoji 😀 è à 漢字", "nbsp\u00a0end", "sep\u2028here", "---", "...", "a\n---\nb",
        new string('x', 500) + " " + new string('y', 500), "colon at end:", "yes", "NO", "0x1F", ".inf",
    ];

    [Theory]
    [MemberData(nameof(AwkwardTexts))]
    public void Text_survives_a_round_trip(string text)
    {
        var story = Sample().Package.Story;
        story = story with { Metadata = story.Metadata with { Title = text } };
        story = story.ReplaceSlide("sl-tall", s => s with
        {
            Title = text,
            Notes = new RichText { Paragraphs = [new Paragraph { Runs = [new Run { Text = text }] }] },
            Objects = s.Objects.Add(new CodeObject { Id = "obj-awkward", Frame = new(0, 0, 10, 10), Language = "text", Source = text }),
        });

        var read = StoryYaml.Read(StoryYaml.Write(story)).Story;

        var slide = read.FindSlide("sl-tall")!;
        Assert.Equal(text, read.Metadata.Title);
        Assert.Equal(text, slide.Title);
        Assert.Equal(text, slide.Notes!.PlainText);
        Assert.Equal(text, ((CodeObject)slide.FindObject("obj-awkward")!).Source);
    }

    [Fact]
    public void Random_texts_survive_a_round_trip()
    {
        const string alphabet = "ab :#-\"'\\\n\n  \t{}[],&*!|>%@`?~.0é😀\u00a0\u2028";
        var random = new Random(1234);
        var story = Sample().Package.Story;
        for (var round = 0; round < 3000; round++)
        {
            var runes = alphabet.EnumerateRunes().ToArray();
            var text = string.Concat(Enumerable.Range(0, random.Next(0, 14)).Select(_ => runes[random.Next(runes.Length)].ToString()));
            var changed = story with { Metadata = story.Metadata with { Title = text } };

            var read = StoryYaml.Read(StoryYaml.Write(changed)).Story;

            Assert.True(text == read.Metadata.Title, $"round {round}: {System.Text.Json.JsonSerializer.Serialize(text)} became {System.Text.Json.JsonSerializer.Serialize(read.Metadata.Title)}");
        }
    }

    [Fact]
    public void Empty_optional_elements_are_kept()
    {
        var story = Sample().Package.Story.ReplaceSlide("sl-tall", s => s with
        {
            Description = new RichText(),
            Notes = RichText.Empty,
            Background = new SlideBackground(),
            Border = new SlideBorder(),
            Objects = [new TextObject { Id = "obj-empty", Frame = new(0, 0, 1, 1), Body = new RichText(), Semantics = new Semantics() }],
        });

        var slide = StoryYaml.Read(StoryYaml.Write(story)).Story.FindSlide("sl-tall")!;

        Assert.NotNull(slide.Description);
        Assert.Single(slide.Notes!.Paragraphs);
        Assert.NotNull(slide.Background);
        Assert.NotNull(slide.Border);
        Assert.Empty(((TextObject)slide.Objects[0]).Body.Paragraphs);
        Assert.NotNull(slide.Objects[0].Semantics);
    }

    private static string SampleText() => File.ReadAllText(Path.Combine(TestData.SampleFolder, StoryYaml.FileName)).ReplaceLineEndings("\n");

    [Theory]
    [InlineData("opacity: 0.9", "opacity: 1.9", "opacity", "obj-picture")]
    [InlineData("target: obj-code}", "target: obj-missing}", "does not exist", "obj-explain")]
    [InlineData("id: obj-arrow", "id: obj-code", "more than one", "obj-code")]
    [InlineData("path: resources/images/pixel.png", "path: ../pixel.png", "relative path", "res-pixel")]
    [InlineData("resource: res-pixel}", "resource: res-total}", "image resource", "obj-picture")]
    public void Invalid_documents_are_rejected_with_a_location(string from, string to, string message, string id)
    {
        var text = SampleText();
        Assert.Contains(from, text);

        var error = Assert.Throws<DocumentFormatException>(() => StoryYaml.Read(text.Replace(from, to)));

        Assert.Contains(message, error.Message);
        Assert.Contains(id, error.Message);
        Assert.True(error.Line > 0, error.Message);
    }

    [Theory]
    [InlineData("  title: Format sample", "  titel: Format sample", "does not have a property 'titel'")]
    [InlineData("  defaultSlideSize: [960, 540]", "  defaultSlideSize: [960]", "list of 2 numbers")]
    [InlineData("trigger: enter", "trigger: later", "not a valid trigger")]
    [InlineData("type: line", "type: spiral", "not a known object type")]
    [InlineData("opacity: 0.9", "opacity: much", "must be a number")]
    [InlineData("format: storypoint", "format: other", "not a StoryPoint document")]
    [InlineData("formatVersion: 1", "formatVersion: 2", "format version 2")]
    [InlineData("presentation:\n  background: \"#000000\"", "presentation: &p\n  background: \"#000000\"", "Anchors")]
    [InlineData("  title: Format sample", "  title: !!str Format sample", "Tags")]
    [InlineData("  title: Format sample", "  title: a\n  title: b", "title")]
    [InlineData("  title: Format sample", "  title: [unclosed", "")]
    public void Malformed_documents_are_rejected_with_a_location(string from, string to, string message)
    {
        var text = SampleText();
        Assert.Contains(from, text);

        var error = Assert.Throws<DocumentFormatException>(() => StoryYaml.Read(text.Replace(from, to)));

        Assert.Contains(message, error.Message);
        Assert.True(error.Line > 0, error.Message);
    }

    /// <summary>An invented version 0 that kept the title at the root.</summary>
    private sealed class FromVersionZero : IStoryMigration
    {
        public int From => 0;

        public void Apply(YamlMappingNode root)
        {
            var title = root.Children[new YamlScalarNode("title")];
            root.Children.Remove(new YamlScalarNode("title"));
            root.Children[new YamlScalarNode("metadata")] = new YamlMappingNode { { "title", title } };
        }
    }

    [Fact]
    public void An_older_version_is_migrated()
    {
        const string old = "format: storypoint\nformatVersion: 0\nid: doc-old\ntitle: Old document\n";

        var result = StoryYaml.Read(old, [new FromVersionZero()]);

        Assert.True(result.Migrated);
        Assert.Equal("Old document", result.Story.Metadata.Title);
        Assert.Contains("formatVersion: 1", StoryYaml.Write(result.Story));
        Assert.Throws<DocumentFormatException>(() => StoryYaml.Read(old));
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("/rooted.txt")]
    [InlineData("a\\b.txt")]
    [InlineData("C:/x.txt")]
    [InlineData("resources/con.txt")]
    public void Unsafe_archive_entries_are_rejected(string entryName)
    {
        var zip = Path.Combine(TestData.NewTemporaryFolder(), "bad" + PackageStore.ZipExtension);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var main = new StreamWriter(archive.CreateEntry(StoryYaml.FileName).Open())) main.Write(SampleText());
            archive.CreateEntry(entryName);
        }

        Assert.Throws<DocumentFormatException>(() => PackageStore.Load(zip));
    }

    [Fact]
    public void The_expanded_size_of_an_archive_is_limited()
    {
        var zip = Path.Combine(TestData.NewTemporaryFolder(), "big" + PackageStore.ZipExtension);
        var sample = Sample().Package;
        PackageStore.Save(sample with { Files = sample.Files.Add("zeros.bin", [.. new byte[1_000_000]]) }, zip, PackageKind.Zip);

        Assert.Throws<DocumentFormatException>(() => PackageStore.Load(zip, limits: new PackageLimits(MaxTotalBytes: 100_000)));
    }

    [Fact]
    public void A_changed_resource_is_reported_and_a_missing_one_is_an_error()
    {
        var folder = Path.Combine(TestData.NewTemporaryFolder(), "story");
        PackageStore.Save(Sample().Package, folder, PackageKind.Folder);
        var code = Path.Combine(folder, "resources", "code", "total.cs");

        File.AppendAllText(code, "// edited\n");
        var loaded = PackageStore.Load(folder);
        Assert.True(loaded.Changed);
        Assert.Single(loaded.Warnings);

        File.Move(code, Path.Combine(TestData.NewTemporaryFolder(), "total.cs"));
        Assert.Throws<DocumentFormatException>(() => PackageStore.Load(folder));
    }

    [Fact]
    public void Saving_over_a_foreign_folder_is_refused()
    {
        var folder = TestData.NewTemporaryFolder();
        File.WriteAllText(Path.Combine(folder, "important.txt"), "keep");

        Assert.Throws<IOException>(() => PackageStore.Save(Sample().Package, folder, PackageKind.Folder));
        Assert.Single(Directory.GetFileSystemEntries(folder));
    }

    [Fact]
    public void A_failed_save_keeps_the_previous_file()
    {
        var zip = Path.Combine(TestData.NewTemporaryFolder(), "keep" + PackageStore.ZipExtension);
        var package = Sample().Package;
        PackageStore.Save(package, zip, PackageKind.Zip);
        var before = File.ReadAllBytes(zip);

        var broken = package with { Files = package.Files.Remove("resources/images/pixel.png") };
        Assert.Throws<DocumentFormatException>(() => PackageStore.Save(broken, zip, PackageKind.Zip));

        Assert.Equal(before, File.ReadAllBytes(zip));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(zip)!));
    }
}

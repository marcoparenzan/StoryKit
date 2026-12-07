namespace StoryImages.Tests;

public class TreeTests
{
    private static ImagesController Project()
    {
        var (images, _, _) = Support.Window();
        Assert.True(images.NewProject("Xmas"), images.Message);
        Assert.True(images.NewItem("Boys", ""), images.Message);
        Assert.True(images.NewItem("Marco", "boys"), images.Message);
        Assert.True(images.NewItem("Nicola", "boys"), images.Message);
        Assert.True(images.NewItem("Basement", ""), images.Message);
        Assert.True(images.SetKind("sfondo"), images.Message);
        return images;
    }

    private static IEnumerable<(string, int)> Shape(ImagesController images) => images.Library.Tree().Select(e => (e.Entry.Id, e.Depth));

    [Fact]
    public void Items_are_added_moved_and_removed_in_the_tree()
    {
        var images = Project();
        Assert.Equal([("boys", 0), ("marco", 1), ("nicola", 1), ("basement", 0)], Shape(images));
        Assert.Equal(["personaggio"], images.Project!.Items.Single(i => i.Id == "marco").Set.Tags);

        Assert.True(images.Shift("nicola", -1), images.Message);
        Assert.False(images.Move("boys", "marco"));
        Assert.True(images.Move("basement", "marco"), images.Message);
        Assert.Equal([("boys", 0), ("nicola", 1), ("marco", 1), ("basement", 2)], Shape(images));

        var folder = images.Library.FolderOf("marco");
        Assert.True(images.Remove("marco"), images.Message);

        Assert.Equal([("boys", 0), ("nicola", 1), ("basement", 1)], Shape(images));
        Assert.True(Directory.Exists(folder));
        Assert.Single(Directory.GetFiles(Path.Combine(images.Library.Root, ".storyimages", "history")));
    }

    [Fact]
    public void Conversations_kept_apart_are_taken_into_the_project_file()
    {
        var images = Project();
        var root = images.Library.Root;
        images.Close();
        Directory.CreateDirectory(Path.Combine(root, "chat"));
        File.WriteAllText(Path.Combine(root, "chat", "marco.yaml"),
            "chat:\n- id: m-1\n  from: you\n  at: \"2026-12-07T10:00:00.0000000+00:00\"\n  text: Round glasses.\n");

        Assert.True(images.Open(images.Library.FolderOf("marco")), images.Message);

        Assert.Equal("Round glasses.", images.Set!.Chat.Single().Text);
        Assert.False(Directory.Exists(Path.Combine(root, "chat")));
        Assert.Contains("Round glasses.", File.ReadAllText(Path.Combine(root, StoryProject.FileName)));
        Assert.True(File.Exists(Path.Combine(root, ".storyimages", "replaced", "chat", "marco.yaml")));
        // Nothing but pictures is left beside the project file.
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "resources"), "*.yaml", SearchOption.AllDirectories));
    }
}

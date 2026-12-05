namespace StoryImages.UI;

public sealed partial class ImagesController
{
    /// <summary>The story being worked on, if any: its style and rules go with every request.</summary>
    public StoryProject? Project { get; private set; }
    public string? ProjectFolder { get; private set; }

    public bool UseProject(string folder) => Try(() =>
    {
        folder = folder.Trim();
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Write the full path of the folder of the project.");
        Project = StoryProject.Open(folder);
        ProjectFolder = folder;
        Report($"Project {Project.Name}.");
    });

    public void LeaveProject()
    {
        (Project, ProjectFolder) = (null, null);
        Notify();
    }

    public bool SetProjectStyle(string style, string rules) =>
        ChangeProject(p => p with { Style = Names.Clean(style).Trim(), Rules = Names.Clean(rules).Trim() });

    public bool InProject(string setFolder) => Project?.Sets.Contains(Path.GetFileName(setFolder), StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>Adds the open set to the project, or takes it off.</summary>
    public bool ToggleInProject() => Session is { } session && ChangeProject(p => p with
    {
        Sets = p.Sets.Contains(session.Slug) ? p.Sets.Remove(session.Slug) : p.Sets.Add(session.Slug),
    });

    // Read again before every change and every request: another window may have written it.
    private bool ChangeProject(Func<StoryProject, StoryProject> change) => ProjectFolder is { } folder && Try(() =>
    {
        var project = change(StoryProject.Open(folder));
        project.Save(folder);
        Project = project;
        Notify();
    });

    /// <summary>The open set as it is to be drawn now.</summary>
    private ImageSet Drawn(ImageSet set)
    {
        if (ProjectFolder is { } folder) Try(() => Project = StoryProject.Open(folder));
        return Project?.Apply(set) ?? set;
    }
}

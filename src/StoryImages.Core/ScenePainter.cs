namespace StoryImages;

/// <summary>Makes the illustration of one scene and keeps it in its item, as a picture made from the project is.</summary>
public static class ScenePainter
{
    public const string Pose = "base";
    private const int MaxReferences = 8;

    /// <param name="folder">The folder of the project of pictures; the scenes are already in it.</param>
    /// <param name="wanted">What should be different or must be in this picture; may be empty.</param>
    public static async Task DrawAsync(string folder, string item, string wanted, IImageMaker maker, TimeProvider time,
        CancellationToken cancellationToken)
    {
        var library = new ImageLibrary(folder);
        var project = StoryProject.Open(folder);
        var session = SetSession.Open(library.FolderOf(item));
        var set = project.Apply(session.Set);
        var request = new PictureRequest(Names.NewId("q"), Pose, Names.Clean(wanted).Trim(), set.Width, set.Height);
        var references = set.References.Where(r => r.Used && File.Exists(session.PathOf(r.File))).OrderBy(r => r.Role)
            .Take(MaxReferences).ToList();
        var prompt = SetAssistant.Prompt(set, request, [.. references.Select(r => (r.File, (ReferenceRole?)r.Role))]);
        var sent = references.Select(r => new ReferenceImage(Path.GetFileName(r.File), Attachments.MediaType(r.File),
            session.Content(r.File) ?? throw new IOException($"'{Path.GetFileName(r.File)}' cannot be read."))).ToList();

        var bytes = await maker.MakeAsync(prompt, Pixels.ShapeFor(request.Width, request.Height), sent, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var png = Pixels.Fit(bytes, request.Width, request.Height) ?? throw new ImageException("The answer is not a picture.");
        if (project.PixelGrid > 0) png = Pixels.Blocks(png, project.PixelGrid) ?? png;

        // Read again: the item may have changed while the picture was made.
        session = SetSession.Open(library.FolderOf(item));
        session.Save(session.Set with
        {
            Chat = session.Set.Chat.Add(new ChatMessage
            {
                Id = Names.NewId("m"), FromUser = true, Text = wanted.Trim().Length > 0 ? request.Description : "Draw the scene.",
                At = time.GetUtcNow(), Requests = [request with { Done = true }],
            }),
        });
        session.AddCandidate(Pose, png, request.Width, request.Height, prompt, maker.Name, time.GetUtcNow());
    }
}

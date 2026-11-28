namespace StoryPoint.Scripting;

/// <summary>The object model of scripts, for the people who write them and for the assistant. A test keeps it complete.</summary>
public static class ScriptApiHelp
{
    public const string Text = """
        story.Title                                      title of the document (read, write)
        story.Slides                                     all the slides, in order
        story.CurrentSlide                               the slide on screen when the script started
        story.Slide(id)
        story.AddSlide(title, width = 960, height = 540)
        story.Object(id)
        story.Selected                                   the objects selected when the script started
        story.FindByRole(role)
        story.Play(sequenceId)                           plays an animation after the script ends
        story.Document                                   the whole document, read only
        story.Execute(command)                           any editor command (C# only)

        slide.Id, slide.Width, slide.Height
        slide.Title, slide.Background, slide.Description, slide.Notes      (read, write)
        slide.Objects                                    back to front
        slide.AddText(text, x, y, width, height, style = null, role = null)
        slide.AddShape(geometry, x, y, width, height, fill = "#0B6E99")    rect, roundRect, ellipse, triangle, diamond
        slide.AddLine(x1, y1, x2, y2, arrow = false, color = "#1B1F24", thickness = 3)
        slide.AddCode(language, source, x, y, width, height)
        slide.Animate(objectId, property, from, to, durationMs, delayMs = 0, trigger = "enter", easing = "ease-in-out")
        slide.Resize(width, height, scale = true)
        slide.Delete()

        object.Id, object.Type
        object.X, object.Y, object.Width, object.Height, object.Rotation, object.Opacity    (read, write)
        object.Text, object.Role                                                          (read, write)
        object.Move(dx, dy)
        object.Fill(color)
        object.Border(color, thickness = 1)
        object.Format(size = 0, color = null, bold = null, font = null)
        object.Delete()

        Lengths are slide units. Python scripts use the same names; give arguments by position, with None for those skipped.
        What a script prints can be written into a text box by the run action of a code block.
        """;
}

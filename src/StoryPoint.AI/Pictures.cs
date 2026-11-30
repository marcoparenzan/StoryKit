namespace StoryPoint.AI;

/// <summary>A picture the assistant proposes to draw for a slide. Nothing is drawn until the person asks.</summary>
public sealed record PictureRequest(string SlideId, string Prompt);

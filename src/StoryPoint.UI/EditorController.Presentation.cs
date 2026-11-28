using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.UI;

/// <summary>Showing one slide at a time. Presenting never changes the document.</summary>
public sealed partial class EditorController
{
    /// <summary>The position of the slide on screen; null when not presenting.</summary>
    public int? Presenting { get; private set; }

    public bool IsPresenting => Presenting is not null;
    public int SlideCount => Session.Story.Slides.Count();

    public Slide? PresentedSlide => Presenting is { } index ? Session.Story.Slides.ElementAtOrDefault(index) : null;

    /// <summary>Starts from the first slide, or from the current one.</summary>
    public bool StartPresentation(bool fromStart)
    {
        if (!HasSlide)
        {
            Report("There is no slide to present.", error: true);
            return false;
        }
        var current = Slide.Id;
        Reset();
        Presenting = fromStart ? 0 : Math.Max(Session.Story.Slides.ToList().FindIndex(s => s.Id == current), 0);
        Notify();
        return true;
    }

    /// <summary>Goes to a slide; positions outside the document are brought inside it.</summary>
    public void ShowAt(int index)
    {
        if (Presenting is null) return;
        Presenting = Math.Clamp(index, 0, Math.Max(SlideCount - 1, 0));
        Notify();
    }

    public void ShowNext() => ShowAt((Presenting ?? 0) + 1);
    public void ShowPrevious() => ShowAt((Presenting ?? 0) - 1);

    /// <summary>Returns to the view used before, on the slide that was on screen.</summary>
    public void EndPresentation()
    {
        if (PresentedSlide is { } shown)
        {
            slideId = shown.Id;
            if (Mode != EditorMode.Slide)
            {
                slideSelection.Clear();
                slideSelection.Add(shown.Id);
                slideAnchor = shown.Id;
            }
        }
        Presenting = null;
        Notify();
    }

    private bool PresentationKey(KeyInfo key)
    {
        switch (key.Key)
        {
            case "ArrowRight" or "ArrowDown" or "PageDown" or " " or "Enter": ShowNext(); return true;
            case "ArrowLeft" or "ArrowUp" or "PageUp" or "Backspace": ShowPrevious(); return true;
            case "Home": ShowAt(0); return true;
            case "End": ShowAt(SlideCount - 1); return true;
            case "Escape": EndPresentation(); return true;
            default: return false;
        }
    }

    // ───── settings ─────

    public bool SetPresentation(Presentation presentation) => Execute("Presentation settings", new SetPresentation(presentation));

    /// <summary>Uses a picture around the slides.</summary>
    public void SetPresentationImage(byte[] bytes, string fileName)
    {
        if (bytes.Length > MaxImageBytes || ImageInfo.Read(bytes) is not { } info)
        {
            Report("Only PNG, JPEG, GIF and WebP images up to 20 MB can be used.", error: true);
            return;
        }
        var resource = Session.Import(bytes, fileName, ResourceKind.Image, info.MediaType);
        var commands = ImmutableArray.CreateBuilder<ICommand>();
        if (Session.Story.Resources.All(r => r.Id != resource.Id)) commands.Add(new AddResource(resource));
        commands.Add(new SetPresentation(Session.Story.Presentation with { BackgroundImage = resource.Id }));
        Execute("Presentation background", [.. commands]);
    }
}

using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using StoryPoint.AI;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Model;

namespace StoryPoint.UI;

public enum PictureStatus { Waiting, Drawing, Done, Failed }

/// <summary>One picture of the series being drawn.</summary>
/// <param name="Took">How long the service took, once it answered.</param>
public sealed record PictureProgress(string SlideId, PictureStatus Status, string? Problem = null, TimeSpan? Took = null);

/// <summary>
/// Drawing the pictures the assistant proposed. It starts only when the person asks, because it costs money. Each
/// picture is placed on its slide as soon as it arrives, as one step that can be undone.
/// </summary>
public sealed partial class EditorController
{
    /// <summary>Marks the pictures made here, so that drawing a slide again replaces its picture.</summary>
    public const string GeneratedTag = "generated";

    private CancellationTokenSource? drawing;

    public string? PicturesUnavailable => pictures is null ? "Pictures cannot be generated." : pictures.Unavailable;
    public string PictureModel => pictures?.Name ?? "";
    public bool IsDrawing => drawing is not null;
    /// <summary>The series in progress: which picture, of how many.</summary>
    public (int Current, int Total) DrawingProgress { get; private set; }
    /// <summary>The state of every picture of the series in progress.</summary>
    public ImmutableArray<PictureProgress> DrawingSeries { get; private set; } = [];
    private long seriesStartedAt, pictureStartedAt;
    public TimeSpan DrawingElapsed => IsDrawing ? Stopwatch.GetElapsedTime(seriesStartedAt) : TimeSpan.Zero;
    /// <summary>How long the picture being drawn has been waited for.</summary>
    public TimeSpan PictureElapsed => IsDrawing ? Stopwatch.GetElapsedTime(pictureStartedAt) : TimeSpan.Zero;

    /// <summary>The time the rest of the series should take, judging by the pictures already answered.</summary>
    public TimeSpan? DrawingRemaining
    {
        get
        {
            var took = DrawingSeries.Where(p => p.Status == PictureStatus.Done && p.Took is not null).Select(p => p.Took!.Value.Ticks).ToList();
            if (!IsDrawing || took.Count == 0) return null;
            var each = TimeSpan.FromTicks((long)took.Average());
            var waiting = DrawingSeries.Count(p => p.Status == PictureStatus.Waiting);
            var current = DrawingSeries.Any(p => p.Status == PictureStatus.Drawing) ? each - PictureElapsed : TimeSpan.Zero;
            return each * waiting + (current > TimeSpan.Zero ? current : TimeSpan.Zero);
        }
    }

    /// <summary>Raised with the error of a picture that could not be made, for the log of the host.</summary>
    public event Action<Exception>? PictureFailed;

    /// <summary>Draws the pictures of an answer that are still to be drawn.</summary>
    public async Task DrawPictures(ChatEntry entry)
    {
        if (IsDrawing || PicturesUnavailable is not null) return;
        var index = chat.IndexOf(entry);
        if (index < 0 || entry.Pictures.IsEmpty) return;

        var session = Session;
        var series = entry.Pictures;
        var left = series;
        var errors = new List<string>();
        using var cancellation = drawing = new CancellationTokenSource();
        var made = 0;
        DrawingSeries = [.. series.Select(p => new PictureProgress(p.SlideId, PictureStatus.Waiting))];
        seriesStartedAt = pictureStartedAt = Stopwatch.GetTimestamp();

        void Mark(int i, PictureStatus status, string? problem = null)
        {
            // The series may have been replaced when another document was opened.
            if (!ReferenceEquals(drawing, cancellation)) return;
            var took = status is PictureStatus.Done or PictureStatus.Failed ? Stopwatch.GetElapsedTime(pictureStartedAt) : (TimeSpan?)null;
            DrawingSeries = DrawingSeries.SetItem(i, DrawingSeries[i] with { Status = status, Problem = problem, Took = took });
            Notify();
        }
        void Fail(int i, string problem)
        {
            errors.Add($"Picture {i + 1}: {problem}");
            Mark(i, PictureStatus.Failed, problem);
        }

        try
        {
            for (var i = 0; i < series.Length; i++)
            {
                var request = series[i];
                DrawingProgress = (i + 1, series.Length);
                pictureStartedAt = Stopwatch.GetTimestamp();
                Mark(i, PictureStatus.Drawing);
                if (session.Story.FindSlide(request.SlideId) is not { } slide)
                {
                    Fail(i, "its slide no longer exists.");
                    left = left.Remove(request);
                    continue;
                }
                var aspect = slide.Size.Width / slide.Size.Height;
                var shape = aspect > 1.2 ? PictureShape.Landscape : aspect < 1 / 1.2 ? PictureShape.Portrait : PictureShape.Square;
                try
                {
                    var picture = await pictures!.GenerateAsync(request.Prompt, shape, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(session, Session)) return;
                    if (Place(request, picture.Bytes) is { } problem) Fail(i, problem);
                    else
                    {
                        made++;
                        left = left.Remove(request);
                        Mark(i, PictureStatus.Done);
                    }
                }
                catch (PictureException e)
                {
                    PictureFailed?.Invoke(e);
                    Fail(i, e.Message);
                    if (e.StopsSeries) break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            errors.Add("Stopped.");
        }
        // The service and its library can fail in ways of their own; none may end the editor.
        catch (Exception e)
        {
            PictureFailed?.Invoke(e);
            errors.Add("The pictures could not be generated.");
        }
        finally
        {
            if (ReferenceEquals(drawing, cancellation)) (drawing, DrawingSeries) = (null, []);
            // The conversation is gone when another document was opened.
            if (ReferenceEquals(session, Session) && index < chat.Count && ReferenceEquals(chat[index], entry))
            {
                var report = new StringBuilder($"{made} of {series.Length} picture(s) added.");
                foreach (var error in errors.Take(8)) report.Append('\n').Append(error);
                chat[index] = entry with { Pictures = left, PictureReport = report.ToString() };
            }
            Notify();
        }
    }

    public void StopDrawing() => drawing?.Cancel();

    /// <summary>Whether a frame hides most of a slide.</summary>
    private static bool Covers(Rect frame, Size slide) =>
        Math.Max(Math.Min(frame.Right, slide.Width) - Math.Max(frame.X, 0), 0)
        * Math.Max(Math.Min(frame.Bottom, slide.Height) - Math.Max(frame.Y, 0), 0) >= 0.8 * slide.Width * slide.Height;

    /// <summary>
    /// Puts a picture on its slide, behind the other objects but in front of pictures that fill the slide. Returns what
    /// went wrong, or null.
    /// </summary>
    private string? Place(PictureRequest request, byte[] bytes)
    {
        if (bytes.Length > MaxImageBytes || ImageInfo.Read(bytes) is not { } info) return "the answer is not a picture that can be used.";
        if (Session.Story.FindSlide(request.SlideId) is not { } slide) return "its slide no longer exists.";

        var resource = Session.Import(bytes, "generated." + info.MediaType[(info.MediaType.IndexOf('/') + 1)..], ResourceKind.Image, info.MediaType);
        // As large as the slide allows, keeping its proportions, in the middle.
        var scale = Math.Min(slide.Size.Width / info.Width, slide.Size.Height / info.Height);
        var (width, height) = (Math.Round(info.Width * scale, 3), Math.Round(info.Height * scale, 3));
        var description = request.Prompt.ReplaceLineEndings(" ");
        var item = new ImageObject
        {
            Id = Model.Ids.New("obj"), Name = "Generated picture", Resource = resource.Id,
            Frame = new Rect(Math.Round((slide.Size.Width - width) / 2, 3), Math.Round((slide.Size.Height - height) / 2, 3), width, height),
            Semantics = new Semantics
            {
                Role = "illustration", Tags = [GeneratedTag],
                Description = description.Length > 1000 ? description[..1000] + "…" : description,
            },
        };

        var commands = new List<ICommand>();
        var old = slide.Objects.Where(o => o is ImageObject && o.Semantics?.Tags.Contains(GeneratedTag) == true).Select(o => o.Id).ToImmutableArray();
        // A picture another object refers to stays: removing it would break the reference.
        if (!old.IsEmpty && !slide.Objects.Flatten().Any(o => o.Semantics?.Relations.Any(r => old.Contains(r.Target)) == true)
            && !slide.Timeline.SelectMany(q => q.Steps).SelectMany(s => s.Animations).Any(a => old.Contains(a.Target)))
            commands.Add(new DeleteObjects(old));
        if (Session.Story.Resources.All(r => r.Id != resource.Id)) commands.Add(new AddResource(resource));
        commands.Add(new AddObjects(slide.Id, [item]));
        commands.Add(new Reorder([item.Id], ZMove.Back));
        // A picture that already fills the slide would hide the new one: it stays underneath it.
        var covering = slide.Objects
            .Where(o => o is ImageObject && !old.Contains(o.Id) && !o.Hidden && o.Opacity >= 1 && Covers(o.Frame, slide.Size))
            .Select(o => o.Id).ToImmutableArray();
        if (!covering.IsEmpty) commands.Add(new Reorder(covering, ZMove.Back));

        var outcome = Session.Execute(new CommandBatch($"Picture for {(slide.Title.Length > 0 ? slide.Title : "a slide")}", [.. commands], ChangeOrigin.Assistant));
        if (!outcome.Success) return outcome.Error;
        Prune();
        EditVersion++;
        return null;
    }
}

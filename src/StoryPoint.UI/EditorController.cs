using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Geometry;
using StoryPoint.Model;
using StoryPoint.Rendering;

namespace StoryPoint.UI;

/// <summary>A pointer event on the canvas, in slide coordinates. <see cref="Scale"/> is screen pixels per slide unit.</summary>
public sealed record PointerInfo(double X, double Y, string? TopId, string? DeepId, string? Handle, bool Shift, bool Ctrl, bool Alt, double Scale);

public sealed record KeyInfo(string Key, bool Ctrl, bool Shift);

/// <summary>An object with its frame and rotation expressed in slide coordinates.</summary>
public sealed record Placed(VisualObject Local, Rect Frame, double Rotation, double ParentRotation);

/// <summary>
/// The state and the actions of the single-slide editor, independent of the browser. All changes to the document go
/// through commands; a gesture in progress is shown as a preview and executed once when it ends.
/// </summary>
public sealed partial class EditorController
{
    private readonly DocumentLocks? locks;
    private readonly RecoveryStore? store;

    private readonly AI.AssistantTurn? assistant;
    private readonly Scripting.IScriptRunner? scripts;
    private readonly IPresentationConverter? converter;
    private readonly Speech.ISpeechRecognizer? speech;
    private readonly AI.IPictureGenerator? pictures;

    /// <param name="locks">Shared by all the editors of a process.</param>
    /// <param name="store">Where copies of unsaved work are kept; none are made without it.</param>
    /// <param name="assistant">The chat assistant; without it the chat explains that none is configured.</param>
    /// <param name="scripts">Runs scripts; without it none can be run.</param>
    /// <param name="converter">Reads and writes PowerPoint files.</param>
    /// <param name="speech">Turns speech into text for the chat.</param>
    public EditorController(Workspace workspace, DocumentLocks? locks = null, RecoveryStore? store = null,
        AI.AssistantTurn? assistant = null, Scripting.IScriptRunner? scripts = null,
        IPresentationConverter? converter = null, Speech.ISpeechRecognizer? speech = null, AI.IPictureGenerator? pictures = null)
    {
        this.assistant = assistant;
        this.scripts = scripts;
        this.converter = converter;
        this.speech = speech;
        this.pictures = pictures;
        Workspace = workspace;
        this.locks = locks;
        this.store = store;
        StartRecovery();
    }

    private const double SnapPixels = 6;
    private const double DragPixels = 3;
    private const double DuplicateOffset = 16;

    private readonly List<string> selection = [];
    private Gesture? gesture;
    private Story? preview;
    private ClipboardContent? clipboard;
    private string? slideId;

    public Workspace Workspace { get; }
    public DocumentSession Session { get; private set; } = DocumentSession.New();
    /// <summary>Name of the document in the workspace; null until saved.</summary>
    public string? DocumentName { get; private set; }

    /// <summary>The document to show: the preview while a gesture is in progress.</summary>
    public Story View => preview ?? Session.Story;
    public Slide Slide => (slideId is null ? null : View.FindSlide(slideId)) ?? View.Slides.FirstOrDefault()
        ?? new Slide { Id = "none" };
    public bool HasSlide => View.Slides.Any();
    public IReadOnlyList<string> Selection => selection;
    public ImmutableArray<Guide> Guides { get; private set; } = [];
    public Rect? Marquee { get; private set; }
    /// <summary>Null fits the slide in the window.</summary>
    public double? Zoom { get; private set; }
    public string? Message { get; private set; }
    public bool MessageIsError { get; private set; }

    public event Action? Changed;

    private void Notify() => Changed?.Invoke();

    public void Report(string message, bool error = false)
    {
        (Message, MessageIsError) = (message, error);
        Notify();
    }

    // ───── document ─────

    private void Load(DocumentSession session, string? name, RecoveryStore.RecoverySlot? recovered = null)
    {
        Session = session;
        DocumentName = name;
        slideId = session.Story.Slides.FirstOrDefault()?.Id;
        locks?.Release(this);
        OpenElsewhere = session.Location is not null && locks?.TryHold(this, session.Location) == false;
        ChangedOnDisk = false;
        recovery?.Track(session, () => DocumentName, recovered);
        // The conversation was about the previous document.
        asking?.Cancel();
        asking = null;
        chat.Clear();
        drawing?.Cancel();
        drawing = null;
        AbandonListening();
        ChatDraft = "";
        ConversionNotes = [];
        // Approvals and runs belong to the document that was open.
        scriptRunning?.Cancel();
        (scriptRunning, CurrentRun, PendingRun, LastReport) = (null, null, null, null);
        approved.Clear();
        Mode = EditorMode.Slide;
        slideSelection.Clear();
        EditVersion++;
        Reset();
    }

    private void Reset()
    {
        selection.Clear();
        (gesture, preview, Marquee, EditingId) = (null, null, null, null);
        pageGesture = null;
        playing = null;
        Guides = [];
    }

    public void NewDocument()
    {
        Load(DocumentSession.New(), null);
        Report("New document.");
    }

    public bool Open(string name, PackageKind kind) => Try(() =>
    {
        var session = DocumentSession.Open(Workspace.PathOf(name, kind));
        Load(session, name);
        var note = OpenElsewhere ? " It is open in another window: you can look and try changes, but save under another name." : "";
        Report($"Opened {name}.{note} {string.Join(" ", session.Warnings)}".TrimEnd(), error: OpenElsewhere);
    });

    /// <summary>Saves under the current name, or under a new one.</summary>
    /// <param name="overwrite">Replace the stored document even if somebody else changed it.</param>
    public bool Save(string? name = null, PackageKind? kind = null, bool overwrite = false)
    {
        ChangedOnDisk = false;
        return Try(() =>
        {
            name ??= DocumentName ?? throw new ArgumentException("The document has no name yet.");
            var format = kind ?? Session.Kind;
            var path = Workspace.PathOf(name, format);
            if (locks?.IsHeldByOther(this, path) == true)
                throw new IOException($"'{Path.GetFileName(path)}' is open in another window. Close it there or save under another name.");
            Session.Save(path, format, overwrite);
            locks?.TryHold(this, path);
            OpenElsewhere = false;
            DocumentName = Path.GetFileName(path);
            Report($"Saved {DocumentName}.");
        });
    }

    private bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is StoryFormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChangedOnDisk = e is DocumentChangedException;
            Report(e.Message, error: true);
            return false;
        }
    }

    public bool Execute(string label, params ICommand[] commands) => Execute(new CommandBatch(label, [.. commands]));

    public bool Execute(CommandBatch batch)
    {
        var outcome = Session.Execute(batch);
        if (!outcome.Success) Report(outcome.Error!, error: true);
        else
        {
            (Message, MessageIsError) = (null, false);
            Prune();
            Notify();
        }
        return outcome.Success;
    }

    private void Prune()
    {
        if (slideId is null || Session.Story.FindSlide(slideId) is null) slideId = Session.Story.Slides.FirstOrDefault()?.Id;
        var slide = slideId is null ? null : Session.Story.FindSlide(slideId);
        selection.RemoveAll(id => slide?.FindObject(id) is null);
        slideSelection.RemoveAll(id => Session.Story.FindSlide(id) is null);
        if (EditingId is not null && slide?.FindObject(EditingId) is null) EditingId = null;
    }

    public void Undo()
    {
        if (!Session.Undo()) return;
        Prune();
        EditVersion++;
        Notify();
    }

    public void Redo()
    {
        if (!Session.Redo()) return;
        Prune();
        EditVersion++;
        Notify();
    }

    public void SetZoom(double? zoom)
    {
        Zoom = zoom is { } z ? Math.Clamp(z, 0.1, 8) : null;
        Notify();
    }

    // ───── slides ─────

    public void SelectSlide(string id)
    {
        if (id == slideId) return;
        Reset();
        slideId = id;
        Notify();
    }

    public void AddSlide()
    {
        var size = Session.Story.Metadata.DefaultSlideSize;
        var slide = new Slide { Id = Ids.New("slide"), Title = $"Slide {Session.Story.Slides.Count() + 1}", Size = size };
        if (Execute("Add slide", new AddSlide(slide) { AfterSlideId = HasSlide ? Slide.Id : null })) SelectSlide(slide.Id);
    }

    public void DuplicateSlide()
    {
        if (!HasSlide) return;
        var copy = Cloner.Slide(Slide);
        if (Execute("Duplicate slide", new AddSlide(copy) { AfterSlideId = Slide.Id })) SelectSlide(copy.Id);
    }

    public void DeleteSlide()
    {
        if (!HasSlide) return;
        var slides = Session.Story.Slides.Select(s => s.Id).ToList();
        var index = slides.IndexOf(Slide.Id);
        var next = slides.Count > 1 ? slides[index == slides.Count - 1 ? index - 1 : index + 1] : null;
        if (Execute("Delete slide", new DeleteSlides([Slide.Id])) && next is not null) SelectSlide(next);
    }

    public void ShiftSlide(int offset)
    {
        if (HasSlide) Execute("Move slide", new ShiftSlide(Slide.Id, offset));
    }

    // ───── selection ─────

    public IEnumerable<Placed> Selected => selection.Select(id => Place(Slide, id)).OfType<Placed>();

    /// <summary>Finds an object and composes the transformations of the groups around it.</summary>
    public static Placed? Place(Slide slide, string id)
    {
        return Find(slide.Objects, []);

        Placed? Find(ImmutableArray<VisualObject> items, ImmutableList<GroupObject> parents)
        {
            foreach (var item in items)
            {
                if (item.Id == id)
                {
                    var absolute = item;
                    for (var i = parents.Count - 1; i >= 0; i--) absolute = Groups.ToParent(parents[i], absolute);
                    return new Placed(item, absolute.Frame, absolute.Rotation, parents.Sum(p => p.Rotation));
                }
                if (item is GroupObject g && Find(g.Children, parents.Add(g)) is { } found) return found;
            }
            return null;
        }
    }

    public void Select(params IEnumerable<string> ids)
    {
        selection.Clear();
        selection.AddRange(ids.Where(id => Slide.FindObject(id) is not null).Distinct());
        Notify();
    }

    public void SelectAll() => Select(Slide.Objects.Select(o => o.Id));

    private ImmutableArray<string> SelectionIds => [.. selection];

    // ───── pointer ─────

    private enum GestureKind { Move, Resize, Rotate, Marquee }

    private sealed record Gesture(GestureKind Kind, Vec Start, ImmutableArray<Placed> Items)
    {
        public Handle Handle { get; init; }
        public Snapper? Snapper { get; init; }
        public bool Started { get; set; }
        public ImmutableArray<string> Previous { get; init; } = [];
    }

    public void PointerDown(PointerInfo p)
    {
        if (Mode == EditorMode.Pages) PagePointerDown(p);
        else SlidePointerDown(p);
    }

    private void SlidePointerDown(PointerInfo p)
    {
        playing = null;
        if (!HasSlide) return;
        var point = new Vec(p.X, p.Y);
        (Message, MessageIsError) = (null, false);

        if (p.Handle is not null && selection.Count == 1 && Place(Slide, selection[0]) is { } only)
        {
            gesture = p.Handle == "rotate"
                ? new Gesture(GestureKind.Rotate, point, [only])
                : Enum.TryParse<Handle>(p.Handle, out var handle)
                    ? new Gesture(GestureKind.Resize, point, [only]) { Handle = handle, Snapper = SnapperFor([only.Local.Id]) }
                    : null;
        }
        else if (p.TopId is null)
        {
            var previous = p.Shift ? SelectionIds : [];
            if (!p.Shift) selection.Clear();
            gesture = new Gesture(GestureKind.Marquee, point, []) { Previous = previous };
        }
        else
        {
            // An object already selected inside a group keeps priority; Ctrl selects inside groups.
            var target = p.Ctrl ? p.DeepId! : selection.Contains(p.DeepId!) ? p.DeepId! : p.TopId;
            if (p.Shift)
            {
                if (!selection.Remove(target)) selection.Add(target);
                else { Notify(); return; }
            }
            else if (!selection.Contains(target))
            {
                selection.Clear();
                selection.Add(target);
            }
            var items = Selected.ToImmutableArray();
            gesture = new Gesture(GestureKind.Move, point, items) { Snapper = SnapperFor(selection) };
        }
        Notify();
    }

    private Snapper SnapperFor(IReadOnlyCollection<string> moving) =>
        new(Slide.Size, Slide.Objects.Where(o => !new[] { o }.Flatten().Any(c => moving.Contains(c.Id))).Select(Shapes.Bounds));

    public void PointerMove(PointerInfo p)
    {
        if (Mode == EditorMode.Pages) PagePointerMove(p);
        else SlidePointerMove(p);
    }

    private void SlidePointerMove(PointerInfo p)
    {
        if (gesture is null) return;
        var point = new Vec(p.X, p.Y);
        var delta = point - gesture.Start;
        if (!gesture.Started && Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y) * p.Scale < DragPixels) return;
        gesture.Started = true;
        var tolerance = SnapPixels / Math.Max(p.Scale, 0.01);
        Guides = [];

        switch (gesture.Kind)
        {
            case GestureKind.Marquee:
                Marquee = Shapes.FromPoints(gesture.Start, point);
                var inside = Slide.Objects.Where(o => Shapes.Intersects(Marquee.Value, Shapes.Bounds(o))).Select(o => o.Id);
                selection.Clear();
                selection.AddRange(gesture.Previous.Union(inside));
                break;

            case GestureKind.Move:
                if (p.Shift) delta = Math.Abs(delta.X) > Math.Abs(delta.Y) ? delta with { Y = 0 } : delta with { X = 0 };
                if (!p.Alt)
                {
                    var box = Shapes.Union(gesture.Items.Select(i => Shapes.Bounds(i.Frame, i.Rotation))).Translate(delta.X, delta.Y);
                    var (correction, guides) = gesture.Snapper!.Snap(box, tolerance);
                    delta += correction;
                    Guides = guides;
                }
                Preview(gesture.Items.Select(i =>
                {
                    var local = delta.Rotate(-i.ParentRotation);
                    return new FrameChange(i.Local.Id, i.Local.Frame.Translate(local.X, local.Y), i.Local.Rotation);
                }));
                break;

            case GestureKind.Resize:
                var item = gesture.Items[0];
                // Images and groups keep their proportions unless Shift is held; for the rest Shift keeps them.
                var keep = item.Local is ImageObject or GroupObject ? !p.Shift : p.Shift;
                if (!p.Alt && !keep && item.Rotation == 0 && item.ParentRotation == 0) delta = SnapResize(item.Frame, gesture.Handle, delta, tolerance);
                var frame = Shapes.Resize(item.Local.Frame, item.Local.Rotation, gesture.Handle, delta.Rotate(-item.ParentRotation), keep);
                Preview([new FrameChange(item.Local.Id, frame, item.Local.Rotation)]);
                break;

            case GestureKind.Rotate:
                var target = gesture.Items[0];
                var center = target.Frame.Center();
                var angle = Math.Atan2(point.Y - center.Y, point.X - center.X) * 180 / Math.PI + 90;
                angle = p.Shift ? Math.Round(angle / 15) * 15 : Math.Round(angle, 1);
                Preview([new FrameChange(target.Local.Id, target.Local.Frame, ((angle - target.ParentRotation) % 360 + 360) % 360)]);
                break;
        }
        Notify();
    }

    private Vec SnapResize(Rect frame, Handle handle, Vec delta, double tolerance)
    {
        var (sx, sy) = Shapes.Direction(handle);
        var guides = ImmutableArray.CreateBuilder<Guide>();
        if (sx != 0)
        {
            var edge = sx < 0 ? frame.X : frame.Right;
            var (value, guide) = gesture!.Snapper!.SnapValue(edge + delta.X, true, tolerance);
            delta = delta with { X = value - edge };
            if (guide is { } g) guides.Add(g);
        }
        if (sy != 0)
        {
            var edge = sy < 0 ? frame.Y : frame.Bottom;
            var (value, guide) = gesture!.Snapper!.SnapValue(edge + delta.Y, false, tolerance);
            delta = delta with { Y = value - edge };
            if (guide is { } g) guides.Add(g);
        }
        Guides = guides.ToImmutable();
        return delta;
    }

    private ImmutableArray<FrameChange> pending = [];

    private void Preview(IEnumerable<FrameChange> changes)
    {
        pending = [.. changes];
        try { preview = new SetFrames(pending).Apply(Session.Story); }
        catch (CommandException) { preview = null; }
    }

    public void PointerUp(PointerInfo p)
    {
        if (Mode == EditorMode.Pages) PagePointerUp(p);
        else SlidePointerUp(p);
    }

    private void SlidePointerUp(PointerInfo p)
    {
        if (gesture is null) return;
        SlidePointerMove(p);
        var done = gesture;
        var changed = preview is not null;
        (gesture, preview, Marquee) = (null, null, null);
        Guides = [];
        if (changed && done.Started)
        {
            var label = done.Kind switch { GestureKind.Resize => "Resize", GestureKind.Rotate => "Rotate", _ => "Move" };
            Execute(label, new SetFrames(pending));
        }
        else Notify();
    }

    public void DoubleClick(PointerInfo p)
    {
        if (Mode == EditorMode.Pages)
        {
            if (p.TopId is not null && View.FindSlide(p.TopId) is not null) ShowSlide(p.TopId);
            return;
        }
        if (p.DeepId is null || Slide.FindObject(p.DeepId) is not { } target) return;
        gesture = null;
        preview = null;
        Select(target.Id);
        if (target is TextObject) BeginTextEdit(target.Id);
        else if (target is CodeObject) CodeRequested?.Invoke();
    }

    /// <summary>Raised when the user asks to edit the selected code block.</summary>
    public event Action? CodeRequested;

    // ───── keyboard ─────

    public bool Key(KeyInfo key)
    {
        if (IsPresenting) return PresentationKey(key);
        if (Mode == EditorMode.Sections) return SectionsKey(key);
        if (Mode == EditorMode.Pages) return PagesKey(key);
        if (IsPreviewing)
        {
            StopPreview();
            if (key.Key == "Escape") return true;
        }
        var step = key.Shift ? 10 : 1;
        switch (key.Key.Length == 1 ? key.Key.ToLowerInvariant() : key.Key, key.Ctrl)
        {
            case ("Delete" or "Backspace", _): DeleteSelection(); return true;
            case ("ArrowLeft", false): Nudge(-step, 0); return true;
            case ("ArrowRight", false): Nudge(step, 0); return true;
            case ("ArrowUp", false): Nudge(0, -step); return true;
            case ("ArrowDown", false): Nudge(0, step); return true;
            case ("Escape", _): gesture = null; preview = null; Marquee = null; Guides = []; Select(); return true;
            case ("z", true) when key.Shift: Redo(); return true;
            case ("z", true): Undo(); return true;
            case ("y", true): Redo(); return true;
            case ("a", true): SelectAll(); return true;
            case ("c", true): Copy(); return true;
            case ("x", true): Cut(); return true;
            case ("v", true): Paste(); return true;
            case ("d", true): Duplicate(); return true;
            case ("g", true) when key.Shift: UngroupSelection(); return true;
            case ("g", true): GroupSelection(); return true;
            default: return false;
        }
    }
}

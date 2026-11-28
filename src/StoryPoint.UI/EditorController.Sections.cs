using System.Collections.Immutable;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Rules;

namespace StoryPoint.UI;

public enum EditorMode
{
    /// <summary>One slide on the canvas.</summary>
    Slide,
    /// <summary>All the slides as thumbnails, by section.</summary>
    Sections,
    /// <summary>The slides composed on pages, as they will be exported.</summary>
    Pages,
}

public sealed partial class EditorController
{
    private readonly List<string> slideSelection = [];
    private string? slideAnchor;

    public EditorMode Mode { get; private set; }
    /// <summary>The slides selected in the sections view.</summary>
    public IReadOnlyList<string> SlideSelection => slideSelection;

    public void ShowSections()
    {
        if (Mode == EditorMode.Sections) return;
        var current = HasSlide ? Slide.Id : null;
        Reset();
        Mode = EditorMode.Sections;
        slideSelection.Clear();
        if (current is not null) slideSelection.Add(current);
        slideAnchor = current;
        Notify();
    }

    /// <summary>Shows one slide on the canvas: the given one, or the current one.</summary>
    public void ShowSlide(string? id = null)
    {
        Mode = EditorMode.Slide;
        if (id is not null) SelectSlide(id);
        Notify();
    }

    private ImmutableArray<string> SlidesInOrder => [.. Session.Story.Slides.Select(s => s.Id)];

    /// <summary>Selected slides in reading order.</summary>
    private ImmutableArray<string> ChosenSlides => [.. SlidesInOrder.Where(slideSelection.Contains)];

    /// <summary>A click selects one slide; Ctrl adds or removes; Shift selects the range from the last click.</summary>
    public void ClickSlide(string id, bool toggle, bool range)
    {
        var order = SlidesInOrder;
        if (range && slideAnchor is not null && order.Contains(slideAnchor))
        {
            var (a, b) = (order.IndexOf(slideAnchor), order.IndexOf(id));
            if (!toggle) slideSelection.Clear();
            for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                if (!slideSelection.Contains(order[i])) slideSelection.Add(order[i]);
        }
        else
        {
            if (toggle)
            {
                if (!slideSelection.Remove(id)) slideSelection.Add(id);
            }
            else
            {
                slideSelection.Clear();
                slideSelection.Add(id);
            }
            slideAnchor = id;
        }
        slideId = id;
        Notify();
    }

    public void SelectAllSlides()
    {
        slideSelection.Clear();
        slideSelection.AddRange(SlidesInOrder);
        Notify();
    }

    /// <summary>Called when a drag starts: dragging a slide outside the selection selects it alone.</summary>
    public void StartDrag(string id)
    {
        if (!slideSelection.Contains(id)) ClickSlide(id, toggle: false, range: false);
    }

    public void DropSlides(string sectionId, string? beforeSlideId)
    {
        var chosen = ChosenSlides;
        if (!chosen.IsEmpty) Execute("Move slides", new MoveSlides(chosen, sectionId) { BeforeSlideId = beforeSlideId });
    }

    /// <summary>Drops the dragged slides after a given slide.</summary>
    public void DropSlidesAfter(string sectionId, string slideBefore)
    {
        var slides = Session.Story.Sections.First(s => s.Id == sectionId).Slides;
        var index = slides.IndexOf(slides.First(s => s.Id == slideBefore));
        DropSlides(sectionId, index + 1 < slides.Length ? slides[index + 1].Id : null);
    }

    public void AddSlideTo(string sectionId)
    {
        var size = Session.Story.Metadata.DefaultSlideSize;
        var slide = new Slide { Id = Model.Ids.New("slide"), Title = $"Slide {Session.Story.Slides.Count() + 1}", Size = size };
        if (Execute("Add slide", new AddSlide(slide), new MoveSlides([slide.Id], sectionId))) ClickSlide(slide.Id, false, false);
    }

    public void DuplicateSelectedSlides()
    {
        var chosen = ChosenSlides;
        if (chosen.IsEmpty) return;
        var commands = new List<ICommand>();
        var copies = new List<string>();
        var after = chosen[^1];
        foreach (var id in chosen)
        {
            var copy = Cloner.Slide(Session.Story.FindSlide(id)!);
            commands.Add(new AddSlide(copy) { AfterSlideId = after });
            if (Session.Story.Layout.Placements.FirstOrDefault(p => p.Slide == id) is { } placement)
                commands.Add(new PutPlacement(placement with { Slide = copy.Id }));
            copies.Add(copy.Id);
            after = copy.Id;
        }
        if (!Execute("Duplicate slides", [.. commands])) return;
        slideSelection.Clear();
        slideSelection.AddRange(copies);
        (slideId, slideAnchor) = (copies[0], copies[0]);
        Notify();
    }

    public void DeleteSelectedSlides()
    {
        var chosen = ChosenSlides;
        if (chosen.IsEmpty) return;
        var order = SlidesInOrder;
        var first = order.IndexOf(chosen[0]);
        var next = order.Skip(first).Concat(order.Take(first).Reverse()).FirstOrDefault(id => !chosen.Contains(id));
        if (!Execute("Delete slides", new DeleteSlides(chosen))) return;
        slideSelection.Clear();
        if (next is not null) ClickSlide(next, false, false);
    }

    private bool SectionsKey(KeyInfo key)
    {
        switch (key.Key.Length == 1 ? key.Key.ToLowerInvariant() : key.Key, key.Ctrl)
        {
            case ("Delete" or "Backspace", _): DeleteSelectedSlides(); return true;
            case ("Escape", _): slideSelection.Clear(); Notify(); return true;
            case ("z", true) when key.Shift: Redo(); return true;
            case ("z", true): Undo(); return true;
            case ("y", true): Redo(); return true;
            case ("a", true): SelectAllSlides(); return true;
            case ("d", true): DuplicateSelectedSlides(); return true;
            default: return false;
        }
    }

    // ───── sections ─────

    public void AddSection()
    {
        var after = Session.Story.SectionOf(slideId ?? "")?.Id;
        Execute("Add section", new AddSection(Model.Ids.New("section"), $"Section {Session.Story.Sections.Length + 1}") { AfterSectionId = after });
    }

    public void RenameSection(string id, string name) => Execute("Rename section", new SetSection(id) { Name = name.Trim() });
    public void CollapseSection(string id, bool collapsed) => Execute(collapsed ? "Collapse section" : "Expand section", new SetSection(id) { Collapsed = collapsed });
    public void SetSectionBreak(string id, BreakKind kind) => Execute("Section on the page", new SetSection(id) { BreakBefore = kind });
    public void ShiftSection(string id, int offset) => Execute("Move section", new ShiftSection(id, offset));
    public void DeleteSection(string id, bool keepSlides) => Execute("Delete section", new DeleteSection(id, keepSlides));

    // ───── description and notes ─────

    public static bool HasTexts(Slide slide) => slide.Description is { IsEmpty: false } || slide.Notes is { IsEmpty: false };

    /// <summary>Stores the description and the notes of a slide; empty text is removed.</summary>
    public bool SetSlideTexts(string id, RichText description, RichText notes) =>
        Execute("Description and notes", new SetSlideTexts(id, description.IsEmpty ? null : description, notes.IsEmpty ? null : notes));

    // ───── meaning, search and rules ─────

    public bool SetSemantics(string objectId, Semantics? semantics) => Execute("Meaning", new SetSemantics(objectId, semantics));

    /// <summary>Goes to a slide and selects an object, wherever it is.</summary>
    public void Reveal(string slide, string objectId)
    {
        ShowSlide(slide);
        Select(objectId);
    }

    public bool SaveRule(Rule rule) => Execute("Save rule", new PutRule(rule));
    public bool DeleteRule(string id) => Execute("Delete rule", new DeleteRule(id));

    /// <summary>Applies rules as one change and says what happened.</summary>
    public void ApplyRules(IReadOnlyCollection<string>? ids = null)
    {
        var plan = RuleEvaluator.Plan(Session.Story, ids);
        if (!plan.Commands.IsEmpty && !Execute(new CommandBatch("Apply rules", plan.Commands, ChangeOrigin.Rule))) return;
        var result = plan.Commands.IsEmpty ? "Nothing to change." : $"Changed {plan.Objects} object(s).";
        Report(string.Join(" ", plan.Notes.Prepend(result)));
    }
}

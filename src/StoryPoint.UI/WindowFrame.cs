namespace StoryPoint.UI;

/// <summary>A rectangle of the page, in the units of the page, from its top left corner.</summary>
public readonly record struct PageArea(double X, double Y, double Width, double Height);

/// <summary>
/// A window whose title bar is drawn by the editor. A host that has one registers it; without it (a browser) the
/// window keeps its own title bar and nothing changes.
/// </summary>
public interface IWindowFrame
{
    /// <summary>
    /// Says where the title bar of the editor is, so that the window can be moved by it, and which parts of it must
    /// receive clicks instead: its controls, or all of it when something covers it.
    /// </summary>
    /// <returns>The width, at the right of the bar, taken by the buttons of the window.</returns>
    double SetTitleBar(PageArea bar, IReadOnlyList<PageArea> controls);
}

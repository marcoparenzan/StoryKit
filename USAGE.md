# StoryPoint — Usage

## Installation

1. Install the **.NET 11 SDK**. Nothing else is needed for the server host.
2. From the repository root:

   ```text
   dotnet run --project src/StoryPoint.Server
   ```

3. Open <http://localhost:5210>. Tested with Microsoft Edge only.

Build output goes to `D:\Dev\BuildArtifacts\StoryPoint` (see `Directory.Build.props`).

### Settings

`src/StoryPoint.Server/appsettings.json`, or environment variables:

| Setting | Meaning | Default |
|---|---|---|
| `StoryPoint:Workspace` (`StoryPoint__Workspace`) | Folder where documents are opened and saved | `Documents\StoryPoint` |
| `StoryPoint:Recovery` (`StoryPoint__Recovery`) | Folder for copies of unsaved work | `%LOCALAPPDATA%\StoryPoint\recovery` |
| `Urls` | Address of the server | `http://localhost:5210` |

The server is for **one user on the same machine**. It has no authentication and refuses remote callers.

## The editor

| To | Do |
|---|---|
| Add objects | Toolbar: Text, Shape, Line, Arrow, Code, Image |
| Select | Click; Shift-click adds or removes; drag on empty space for a box |
| Select inside a group | Ctrl-click |
| Move, resize, rotate | Drag the object, a square handle, or the round handle |
| Disable snapping | Hold Alt |
| Keep proportions while resizing | Hold Shift (images and groups keep them unless Shift is held) |
| Rotate in 15° steps | Hold Shift while rotating |
| Edit text | Double-click; Escape or click outside to finish |
| Edit code | Double-click the block |
| Format | Property bar above the slide; Ctrl+B, Ctrl+I, Ctrl+U while editing text |
| Arrange | Toolbar: Arrange (order, align, distribute), Group, Ungroup |
| Slides | Buttons above the thumbnails: add, duplicate, move, delete |
| Slide size, background, border | Slide… |
| Palette and shared styles | Styles… |

Keyboard: Ctrl+Z / Ctrl+Y undo and redo, Ctrl+C / X / V / D copy, cut, paste, duplicate, Ctrl+A select all,
Ctrl+G / Ctrl+Shift+G group and ungroup, Delete, arrows (Shift: 10 units), Ctrl+S save, Escape clears the selection.

The clipboard is internal to the application: it does not exchange content with other programs.

## Sections, notes, meaning and rules

| To | Do |
|---|---|
| See all the slides | Toolbar: **Sections** (**Editor** goes back) |
| Select slides | Click; Ctrl-click adds or removes; Shift-click selects a range; Ctrl+A all |
| Reorder, move to another section | Drag. Dropping on the left half of a slide inserts before it, on the right half after it |
| Duplicate, delete | Buttons, Ctrl+D, Delete |
| Open a slide | Double-click, or Enter |
| Sections | Add section; type a name; collapse; move up or down; choose its effect on the page; delete, keeping or removing its slides |
| Description and notes | **Notes…** (or the ✎ mark on a slide). Basic formatting; Save or Cancel |
| Say what an object is | Select it, **Meaning…**: role, level, description, tags, relations |
| Find objects | **Find…**: by text, role, type, language, tag, section or current slide; click a result to go to it |
| Rules | **Rules…**: an instruction in words, a scope, an optional condition, and placements by role in percent of the slide with an optional style. **Apply** changes the objects as one undoable step |

The words of a rule are only a note for now: what is applied is the list of placements.

## Presentation

| To | Do |
|---|---|
| Start | **▶ Present** (from the current slide) or **From start** |
| Next slide | →, ↓, Page Down, Space, Enter, or a click |
| Previous slide | ←, ↑, Page Up, Backspace |
| First, last | Home, End |
| Full screen on or off | F |
| End | Esc, or **✕ End** |
| Background around the slides | **Screen…**: a color or a picture (the picture fills the screen, keeping its proportions) |

Presenting shows the stored slides; animations and transitions are not played yet.

## Pages and PDF

Open **Pages**. What you see is what is exported.

| To | Do |
|---|---|
| Paper | Format (A3, A4, A5, custom), orientation, margins, gaps, paper color; sliders preview while you move them |
| Flow | Slides follow one another in rows; set the default width and the alignment |
| Grid | Rows × columns per page, or **One per page**; slides are fitted and centred in equal cells |
| One slide's size | In flow, select it and drag its corner handle (Alt: no snapping to the full width), or type the width |
| Breaks | Select slides, "Before it": new row or new page. Sections have their own setting in the Sections view |
| Borders | Select slides, **Border…**; shared border styles are in **Styles…** |
| Problems | Slides that do not fit are listed and outlined in red; nothing is shrunk or reordered |
| Export | **Export PDF** downloads the file. Descriptions and notes are not in it |

## Saving and unsaved work

- **Save as…** stores a folder or a `.storypoint` ZIP file in the workspace. Opening or creating a document with
  unsaved changes asks first. There is no automatic save of the document itself.
- A **recovery copy** of unsaved changes is kept apart from the document. If a window or the server ends before
  saving, the next window offers to restore or delete it (also from "Open…" → "Unsaved work…").
- A document open in two windows can be saved only by the first one; the other shows **open in another window**
  and can save under another name.
- If the stored document was changed by something else, saving asks before replacing it.

## Tests

```text
dotnet test
```

### Browser check

It drives the running editor in the installed Microsoft Edge; no browser is downloaded. Run it from the repository root. Build, start the server on an
empty workspace, then in a second terminal:

```text
dotnet run --file ops/BrowserSmoke.cs -- http://localhost:5210/ <workspaceFolder> <screenshotFolder>
```

Pass the same workspace folder the server uses. The check creates documents there, so use a temporary folder, and
give the server an empty recovery folder too (`StoryPoint__Recovery`).
Rebuild the whole solution after changing files under `wwwroot`, otherwise the server serves a stale file list.

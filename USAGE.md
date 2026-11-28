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

**Saving.** "Save as…" stores a folder or a `.storypoint` ZIP file in the workspace. Opening or creating a document
with unsaved changes asks first. There is no automatic save.

## Tests

```text
dotnet test
```

### Browser check

It drives the running editor in the installed Microsoft Edge; no browser is downloaded. Build, start the server on an
empty workspace, then in a second terminal:

```text
dotnet run --file ops/BrowserSmoke.cs -- http://localhost:5210/ <workspaceFolder> <screenshotFolder>
```

Pass the same workspace folder the server uses. The check creates documents there, so use a temporary folder.
Rebuild the whole solution after changing files under `wwwroot`, otherwise the server serves a stale file list.

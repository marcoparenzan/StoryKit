# StoryPoint — Usage

## Install the commands

```powershell
dotnet run --file ops/InstallCommands.cs          # all three; run again to update
```

installs the global .NET tools `storypoint`, `storywords` and `storyimages`. Each starts its local server (ports 5210,
5220, 5230) and opens the browser; Ctrl+C stops it. `--no-browser` and `--urls` are accepted, and settings can be given
as arguments, for example `storywords --StoryWords:Folder=D:\Ideas`. Installed commands do not read user secrets: they
find the services through `RALFAI_CONFIG_PATH` (see below) or environment variables.
`dotnet run --file ops/InstallCommands.cs -- --uninstall` removes them.

## Installation

1. Install the **.NET 11 SDK**. Nothing else is needed for the server host.
2. From the repository root:

   ```text
   dotnet run --project src/StoryPoint.Server
   ```

3. Open <http://localhost:5210>. Tested with Microsoft Edge only.

Build output goes to `D:\Dev\BuildArtifacts\StoryPoint` (see `Directory.Build.props`).

The **first build needs the internet** also for one program: the official standalone Tailwind CSS compiler
(version pinned in `src/StoryPoint.UI/Tailwind.targets`, about 110 MB) is downloaded from its GitHub release into
`D:\Dev\BuildArtifacts\tools\tailwindcss`, and its checksum is verified at every build. Nothing is installed on the
system and no Node is needed.

### Desktop application (Windows)

1. Once, install the workload; Windows asks for an administrator's confirmation:

   ```text
   dotnet workload install maui-windows
   ```

2. From the repository root:

   ```text
   dotnet run --project src/StoryPoint.Desktop
   ```

That runs it from the build output. It needs the .NET 11 runtime and the WebView2 runtime that Windows 11 includes.
It is not part of `StoryPoint.slnx`, so that the rest builds without the workload.

#### In the Start menu

From the repository root, with StoryPoint closed:

```text
dotnet run --file ops/Install.cs
```

This installs it for the current user, without an administrator: the program in
`%LOCALAPPDATA%\Programs\StoryPoint` and **StoryPoint**, with its icon, in the Start menu (from there it can be
pinned to Start or to the task bar). **Run the same command to update it**: the installed copy does not follow the
sources. `dotnet run --file ops/Install.cs -- --uninstall` removes it; documents, settings and recovery copies stay.
What is replaced or removed goes to `D:\Dev\BuildArtifacts\trash`.

It reads the settings below from **user secrets** (shared with the server) and **environment variables**; it has no
`appsettings.json`. It uses the same document and recovery folders as the server.

The window has one title bar, the editor's: drag it by an empty part to move the window, double-click it to maximize;
the window buttons are at its right.

Differences from the browser: documents are opened and saved, and PDF and PowerPoint files exported, with the
**dialogs of Windows**, anywhere on your computer; the presentation fills the screen of the window; closing a window
with unsaved changes asks first.

### Settings

`src/StoryPoint.Server/appsettings.json`, or environment variables:

| Setting | Meaning | Default |
|---|---|---|
| `StoryPoint:Workspace` (`StoryPoint__Workspace`) | Folder of the documents: the browser opens and saves only there, the desktop dialogs start there | `%USERPROFILE%\StoryPoint` |
| `StoryPoint:Recovery` (`StoryPoint__Recovery`) | Folder for copies of unsaved work | `%LOCALAPPDATA%\StoryPoint\recovery` |
| `Urls` | Address of the server | `http://localhost:5210` |

The server is for **one user on the same machine**. It has no authentication and refuses remote callers.

### The assistant (optional)

The chat needs a model deployed on Azure AI Foundry. Give these settings to the server, **never** in the repository:

| Setting | Meaning |
|---|---|
| `AzureAIFoundry:Endpoint` | Resource or project address (https) |
| `AzureAIFoundry:ApiKey` | Key |
| `AzureAIFoundry:ModelId` | Deployment name; it must support tool calls |
| `AzureAIFoundry:Api` | `responses` (default) or `chat` |
| `AzureAIFoundry:ImageModelId` | Deployment of an image model; without it no picture can be generated |
| `AzureAIFoundry:ImageQuality` | Optional: `low`, `medium` or `high` (default: the service decides) |

With user secrets:

```text
dotnet user-secrets set "AzureAIFoundry:ApiKey" "<key>" --project src/StoryPoint.Server
```

or point to a JSON file that already has an `AzureAIFoundry` section (only that section is read):

```text
dotnet user-secrets set "StoryPoint:AiConfigFile" "<path of the file>" --project src/StoryPoint.Server
```

The file may also be named by `StoryKit:AiConfigFile`, which [StoryWords](docs/storywords/USAGE.md) shares.

**If RalfAI is set up, nothing else is needed:** without the settings above, the file named by `RALFAI_CONFIG_PATH`
(or the `config.json` of that folder) is read, again only the sections named here. The model client is made by
RalfAI's own factory, so `AzureAIFoundry:ContextModels` can give `storypoint`, `storywords` or `storyimages` a model of
its own.
Environment variables work too (`AzureAIFoundry__ApiKey`, `StoryPoint__AiConfigFile`). User secrets are read only
in the Development environment. The server log says which model is used, or what is missing.

**Requests cost money** and send your message and the content of the document to that service. A request used
about 11,000 to 25,000 tokens in the tests; the chat shows the count of each answer.

### Speech input (optional)

Speaking into the chat uses Azure AI Speech. It needs the assistant too.

| Setting | Meaning |
|---|---|
| `AzureSpeech:ApiKey` | Key of the Speech resource |
| `AzureSpeech:Region` | Its region, for example `italynorth` (or `AzureSpeech:Endpoint`, an https or wss address) |
| `AzureSpeech:RecognitionLanguage` | The language you speak, for example `it-IT` (default `en-US`) |

They are given like those of the assistant; the file named by `StoryPoint:AiConfigFile` may hold both sections.
**Your voice is sent to that service and recognition costs money.** The Speech SDK is Microsoft software under its
own licence and may send usage data to Microsoft.

## The editor

At the top, the **title bar** (Save, Undo, Redo, the title of the document, **Present**, **Assistant**) and the
toolbar tabs. At the bottom, the **status bar**: slide number, name and state of the document, messages, buttons for
the three views and the presentation, slide size and zoom.

| Tab | Tools |
|---|---|
| File | New, New pages…, Open…, Save as…, PowerPoint…; on the desktop also Save as folder… and Unsaved work… |
| Home | Clipboard, Text, Shape, Line, Arrow, Code, Image, Import slides…, Arrange, Group, Lay out…, Hide |
| Design | Slide…, Meaning…, Styles…, Rules… |
| Animate | Animations… |
| Develop | Scripts… |
| Slide Show | From start, Screen… |
| View | Editor, Sections, Pages, Notes…, Find… |

Scripts, code blocks and the code shown before a run are edited and read in the **Monaco editor** (the editor of
Visual Studio Code), with colors for the language of the block, YAML included. Press Ctrl+M to let Tab move to the
next control instead of indenting.

| To | Do |
|---|---|
| Add objects | Home: Text, Shape, Line, Arrow, Code, Image |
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
| Keep an object but not show it | **Hide**; **Hidden (n)…** shows it again |
| Slide size, background, border | Slide… (ready sizes include A4 and A3, upright and landscape) |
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

## Composing slides by hand

The **Pages** view composes the slides of a document automatically (see [Pages and PDF](#pages-and-pdf)). To place
them freely, make **another document** of sheets and copy slides into it.

| To | Do |
|---|---|
| Start | File: **New pages…**, then A4, A3, A5 or a custom size, upright or landscape. Each slide of this document is a sheet |
| Show the slides of a document | Home: **Import slides…** opens a panel beside the sheet and stays open. Choose the document in its list, or on the desktop with **Choose file…** |
| Add one | Click it: it goes to the first free place, from the top and the left, with the same longer side as the one before. Or drag it where you want it |
| Next sheet | **New page** in the panel, then go on adding; the panel marks the slides already used and on which pages |
| Add the rest | **Add all not used yet** (on an empty sheet, in a grid) |
| Move, resize | As any object; a copied slide always keeps its proportions |
| Border | Select one or more copies: **Border** (color or none), **Width**, **Dash**, **Radius** in the bar above the sheet |
| Place them again | **Lay out…**: grid (columns, 0 = automatic) or flow (same width), margin and space; the selected slides and pictures, or all the copied slides |
| Leave one out for now | **Hide**; **Hidden (n)…** brings it back. Hidden objects stay in the file and are not presented or exported |
| Add shapes and texts | Home, as on any slide |
| Follow the original | Select copies, **Update from original**; with nothing selected, **Update all copied slides** |
| Use another original | Select one copy, **Choose original…** (also after a document was moved or renamed) |
| Export | **Pages**, **Export PDF**: one page per sheet, at real size |

A copy is **self-contained**: the document opens and exports also without the original. It shows the slide in its
static state (see [Animations](#animations)), without animations, notes, run actions or hidden objects; shared
styles and palette colors become formatting of its own, and pictures are copied. It cannot be edited inside: change
the original and update. Updating keeps position, width and border; the height follows if the slide changed shape.
The original is read **as last saved**.

The list of the panel holds the documents opened, saved or used lately, the originals of the copies of the open
document and those of the documents folder; the open document is not in it. The panel opens on the document chosen
before, otherwise on the original of the latest copy, so it need not be chosen again. The list of recent documents
is a local file, `recent.txt`, beside the recovery folder (`%LOCALAPPDATA%\StoryPoint` by default).

The copy remembers where it comes from: the name of the document when it is in the documents folder, otherwise its
**full path, which is then stored in the file** (it may contain your user name; choose another original or send the
PDF if that matters). The browser reads originals only from the documents folder.

## Presentation

| To | Do |
|---|---|
| Start | **▶ Present** (from the current slide) or **From start** |
| Forward | →, ↓, Page Down, Space, Enter, or a click |
| Play an animation started by command | The ♪ buttons next to the controls |
| Back | ←, ↑, Page Up, Backspace |
| First, last | Home, End |
| Full screen on or off | F |
| End | Esc, or **✕ End** |
| Background around the slides | **Screen…**: a color or a picture (the picture fills the screen, keeping its proportions) |

Forward first finishes what is moving, then plays the next click animation, then goes to the next slide. Back
takes back the last click animation, then returns to the previous slide with its animations done. Presenting never
changes the document.

## Animations

**Animations…** (editor toolbar) works on the current slide.

| To | Do |
|---|---|
| Animate an object | Choose object, effect (fade in, move in, grow, spin) and when it starts, then **Add** |
| When it starts | When the slide is shown, at the next click, or on command |
| Adjust | In the table: object, property (x, y, width, height, rotation, opacity), from, to, duration, delay, easing |
| At the same time, or after | **＋** adds to the same step; **Add a step after** follows it |
| Try it | **▶** on a sequence, or **▶ Apply and preview**; Escape or **■ Stop preview** ends it |
| Move objects between slides | Choose "move objects that continue" for the slide, and give the objects the same continuity name — or select one object first and choose what it continues |
| What PDF and pages show | `final` (default), `initial`, or a moment such as `step:1@250ms` (second unit, 250 ms) |

Nothing is stored until **Apply**; everything applied is one undo step.

## Scripts

Scripts change the document through the same commands as the editor. **A script runs with your own rights: it can
read and change your files and use the network.** The separate process limits time (30 s) and memory (768 MB) and
cannot start other programs; it is not a sandbox. Run only code you understand and trust.

| To | Do |
|---|---|
| Write one | **Scripts…**: name, C# or Python, code; **Save** stores it in the document |
| Run it | **Save and run…**; the first time, and after every change of the code, you see the code and agree |
| Make a code block runnable | **Edit code…** → Run action: its own code or a script, and the text box that receives what it prints |
| Run a code block | Select it, **▶ Run…** |
| Stop | **Stop** while it runs |

All the changes of a run are applied together after it ends, as one undo step; a script that fails, is stopped, or
ends after you changed the same things changes nothing. Opening a document never runs anything. Scripts run only
on Windows.

```csharp
var slide = story.AddSlide("Dots", 720, 720);
for (var i = 0; i < 5; i++) slide.AddShape("ellipse", 60 + i * 120, 320, 80, 80);
Console.WriteLine($"{story.Slides.Length} slides");
```

```python
slide = story.CurrentSlide
box = slide.AddText("Hello", 40, 40, 300, 60, None, "caption")
slide.Animate(box.Id, "opacity", 0, 1, 500)
```

The full list of what a script can use is in the Scripts window.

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

## PowerPoint

**PowerPoint…** (toolbar). PowerPoint does not need to be installed. Both directions can lose features; after each
conversion a table says what was lost, adapted or ignored, and on which slides.

| To | Do |
|---|---|
| Export | Choose the slide shape (that of new slides here, 16:9, 4:3 or square) and the color around slides of another shape, **Export .pptx**. The open document is not changed |
| Import | **Choose a .pptx file…** (up to 100 MB). It becomes a new, unsaved document; unsaved changes are asked about first |

Exported objects stay editable: text with its formatting and lists, shapes, lines, pictures (PNG, JPEG, GIF),
groups, backgrounds, notes and sections. Every slide is scaled to fit the chosen shape. Animations, transitions,
descriptions, meaning, scripts, rules, the page composition and hidden objects are not exported; code becomes colored
text, and a copied slide becomes a group of objects (what reaches beyond its edges is then visible).

Imported: slide size, order and sections, text with the formatting inherited from layouts and master, pictures,
simple shapes, lines, groups, backgrounds, master and layout decorations, notes; tables become text boxes. The
native format remains the complete one: do not expect a document to survive export and import unchanged.

## Assistant

Open **✦ Assistant**. Write what you want; Enter sends, Shift+Enter starts a new line.

- It knows the view, the current slide, the selection and the page layout.
- It can read and search the document; add, change, arrange and delete slides, sections and objects; set meanings,
  descriptions, notes, rules, styles and the page layout; and offer the PDF as a download button.
- Everything one answer changes is applied together when it finishes, as **one undo step** (also from the chat).
  If you change the same things while it works, nothing is applied and it says so. **Stop** cancels.
- Buttons: generate the slide from its description, describe the slide, suggest meanings. The slide size dialog can
  ask it to recompose a slide; a rule can have its placements written from its instruction.
- It can edit animations, transitions, scripts and run actions. It **cannot run code**: it offers a button, and you
  see the code and agree as for any run.
- It can offer a PowerPoint export (you choose the options). It cannot import files: insert picture files with
  **Image…**.
- While it works, the chat shows what it is doing, the time passed, the last things done and the words of the answer
  as they arrive. The status bar shows that it is working also when the chat is closed. **Stop** changes nothing.
- The conversation lasts as long as the window and the document; it is not saved.

### Pictures

With an image model configured, ask for example "Draw this story as black and white comic panels, one per slide".

1. The assistant adds the slides that are missing and **proposes** a description for each picture, with a common
   style. Nothing is drawn yet; open "picture(s) proposed" to read the descriptions.
2. Press **Generate N picture(s)**. **Each picture is a paid request** to the image service, which receives the
   description; one can take up to a minute.
3. The chat lists the slides of the series with their state and time, a progress bar and, after the first picture,
   the time left. Click a name to see its slide.
4. Every picture is placed on its slide as it arrives, behind the other objects but over a picture that already fills
   the slide (which stays underneath); one undo step each. **Stop** keeps those already drawn. What failed can be
   generated again with the same button.

Drawing a slide again replaces the picture made before; pictures you inserted yourself stay.
- The conversation lasts as long as the window and the document; it is not saved.

### Speaking

| To | Do |
|---|---|
| Dictate | Press 🎤 and allow the microphone the first time. The sentence appears while you say it, then goes into the message box |
| Correct | Type in the box, also while listening: new sentences are added at the end |
| Stop | Press ■; it also stops when you send, close the chat, open another document, or after 5 minutes |
| Send | **Send**. Nothing spoken is sent to the assistant before that |

## Saving and unsaved work

A document is either one **`.storypoint` file** (a ZIP) or a **folder** with a `story.yaml` and its pictures. The
status bar shows its name (point at it to see the whole path), and every save says where it wrote.

| To | Desktop application | Browser |
|---|---|---|
| Open | **Open…**: choose a `.storypoint` file, or enter a document folder and choose its `story.yaml` | **Open…** lists the documents of the workspace |
| Save under a name | **Save as…**: the Windows save dialog writes a `.storypoint` file | **Save as…**: name and kind; the window shows the full path |
| Save as a folder | **Save as folder…**: choose or make an empty folder | **Save as…** → Folder |
| Export | PDF and PowerPoint ask where to save | The file is downloaded |

**Save** (Ctrl+S) writes where the document is. The dialogs start beside the open document, otherwise in the
workspace: `%USERPROFILE%\StoryPoint`, a folder that is not synchronized. Earlier versions used
`Documents\StoryPoint`; documents saved there stay there (open them from the desktop application, move them, or set
`StoryPoint:Workspace`).

- Opening or creating a document with unsaved changes asks first. There is no automatic save of the document itself.
- A **recovery copy** of unsaved changes is kept apart from the document. If a window or the server ends before
  saving, the next window offers to restore or delete it (also from "Unsaved work…": in the File tab on the desktop,
  under "Open…" in the browser).
- A document open in two windows can be saved only by the first one; the other shows **open in another window**
  and can save under another name.
- If the stored document was changed by something else, saving asks before replacing it.

## Tests

```text
dotnet test
```

Tests that call a real model are skipped. To run them (they cost money), set `STORYPOINT_AI_CONFIG` to a JSON file
with an `AzureAIFoundry` section, then:

```text
dotnet test --filter-class "StoryPoint.Tests.RealAssistantTests" --output Detailed
```

### Browser check

It drives the running editor in the installed Microsoft Edge; no browser is downloaded. It also runs C# and Python
scripts of its own. Run it from the repository root. Build, start the server on an empty workspace, then in a
second terminal:

```text
dotnet run --file ops/BrowserSmoke.cs -- http://localhost:5210/ <workspaceFolder> <screenshotFolder>
```

Pass the same workspace folder the server uses. The check creates documents there, so use a temporary folder, and
give the server an empty recovery folder too (`StoryPoint__Recovery`).
Rebuild the whole solution after changing files under `wwwroot`, otherwise the server serves a stale file list.

### Picture check (optional, real service, paid)

```text
set STORYPOINT_IMAGE_CONFIG=<JSON file with an AzureAIFoundry section that has ImageModelId>
dotnet test --filter-class "StoryPoint.Tests.RealPictureTests" --output Detailed
```

### Speech checks (optional, real service)

One test calls Azure Speech, with audio made by a Windows voice of the configured language:

```text
set STORYPOINT_SPEECH_CONFIG=<JSON file with an AzureSpeech section>
dotnet test --filter-class "StoryPoint.Tests.RealSpeechTests" --output Detailed
```

The whole path through the browser, with the server configured for the assistant and speech (Edge uses that audio as
its microphone; nothing is sent to the assistant):

```text
dotnet run --file ops/SpeechCheck.cs -- http://localhost:5210/ <outputFolder> it-IT
```

### Desktop check

Starts the built application with test folders, drives it through the debugging port of its web view, answers the
file dialogs of Windows and the question asked on closing, and ends it. Windows and dialogs open on the screen: **do
not use the computer meanwhile** — keys typed then go into the dialogs and make the check fail.

```text
dotnet build src/StoryPoint.Desktop
dotnet run --file ops/DesktopCheck.cs -- <path of StoryPoint.Desktop.exe> <outputFolder> [aiConfigFile]
```

With a configuration file it checks speech too, with the real service.

### PowerPoint check (optional)

Needs PowerPoint installed; does nothing while PowerPoint is open. It starts a hidden PowerPoint, opens an exported
file, renders its slides to pictures, then imports a presentation made by PowerPoint and exports it again:

```text
dotnet run --file ops/PowerPointCheck.cs -- <outputFolder>
```

Opening is checked by the run; compare the pictures by eye.

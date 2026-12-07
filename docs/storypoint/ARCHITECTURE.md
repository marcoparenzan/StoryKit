# StoryPoint — Architecture (as implemented, phases 1 to 7)

## Projects

All under `src/`. Those of StoryPoint are prefixed `StoryPoint.` (tests in `tests/StoryPoint.Tests`). The
repository also holds [StoryWords](../storywords/ARCHITECTURE.md), [StoryImages](../storyimages/ARCHITECTURE.md)
and the `StoryKit.*` projects: libraries that depend on no application.

| Shared project | Contents | References |
|---|---|---|
| `StoryKit.Packages` | Files of a document in a folder or ZIP, strict YAML, documents folder, locks, recent documents | — ; YamlDotNet |
| `StoryKit.AI` | Contracts of the assistant and of the image maker, attachments | Microsoft.Extensions.AI.Abstractions |
| `StoryKit.AI.AgentFramework` | Azure AI Foundry: assistant (Microsoft Agent Framework), image maker with reference pictures, external settings file; the model client is made by RalfAI | StoryKit.AI; RalfAI.Providers (local feed); Microsoft.Agents.AI |
| `StoryKit.UI` | The shared look, the Tailwind build step, `Modal` | — |
| `StoryKit.Speech` | Recognizer and session contracts, audio format | — |
| `StoryKit.Speech.Azure` | Azure AI Speech adapter | StoryKit.Speech; Microsoft.CognitiveServices.Speech |
| `StoryKit.Highlighting` | `ICodeHighlighter` and the plain one | — |
| `StoryKit.Highlighting.TextMate` | Colours with TextMate grammars | StoryKit.Highlighting; TextMateSharp |
| `StoryKit.Scripting.CSharp` | C# for the CodeSharp contract | CodeSharp; Roslyn |

Projects of StoryPoint:

| Project | Role | References |
|---|---|---|
| `Model` | Immutable document, ids, tree edits, invariants (`StoryValidator`) | — |
| `Format` | YAML reader and writer, migrations, folder and ZIP packages | Model; YamlDotNet |
| `Geometry` | Rotated frames, resize, align, distribute, snapping | Model |
| `Commands` | Every change to a document; batches; cloning | Model, Geometry |
| `Application` | `DocumentSession` (undo, versions, files), clipboard, workspace, locks, recovery | Commands, Format |
| `Rules` | Search by meaning; evaluation of structured rules into commands | Model, Commands |
| `Text` | Bundled fonts, shaping, line breaking | Model, Geometry; HarfBuzzSharp |
| `Layout` | Page layout engine, page formats | Model |
| `Animation` | Evaluation of timelines and of the transition between slides | Model |
| `Rendering` | Display lists of slides and pages, style resolution, SVG writer, export contract | Model, Geometry, Text, Layout, Animation |
| `Export.Pdf` | PDF writer | Rendering; SkiaSharp |
| `Interop.Pptx` | PowerPoint import and export with a report | Application, Rendering, Animation; DocumentFormat.OpenXml |
| `Scripting` | The `story` object model, runner contract, worker protocol, limited process | Commands, Format; CodeSharp |
| `ScriptWorker` | The process that runs one script | Scripting, StoryKit.Scripting.CSharp; PySharp.CodeSharp |
| `AI` | Tools, draft of a turn, proposed pictures. No framework, no provider | Application, Rules, Layout, Scripting; StoryKit.AI |
| `UI` | `EditorController`, Blazor components, small JavaScript modules | Application, Rendering, Rules, AI, Animation, Scripting, StoryKit.Speech, StoryKit.UI |
| `Hosting` | What every host registers; settings; the generated files of the page | UI and the adapters (Export.Pdf, Interop.Pptx, Scripting, and the StoryKit ones) |
| `Server` | Blazor Server host | Hosting, ScriptWorker |
| `Desktop` | .NET MAUI host with a BlazorWebView (not in `StoryKit.slnx`) | Hosting, ScriptWorker; Microsoft.Maui |

Only `UI` and the hosts know about Blazor.

## Flow of a change

```text
browser event ─> EditorController ─> command batch ─> DocumentSession.Execute
                       │                                  │ applies all or nothing, validates
                       └─ preview during a gesture        └─> new Story ─> SlideRenderer ─> SVG
```

- The document is an immutable value. Undo keeps earlier values (200 steps); unchanged parts are shared.
- A batch applies its commands in order to a local value, then checks every invariant. A failure changes nothing.
- `BaseVersion` rejects a batch that touches an element changed since that version. Changes are found by comparing
  object identity; commands do not declare what they read, so only written elements are protected. To be revisited
  with the AI chat.
- Dirty means "the current value is not the saved one".

## Protection of work

| Mechanism | What it does |
|---|---|
| `DocumentLocks` (one per process) | One editor holds each document; the others cannot save to it |
| Fingerprint of the stored document | A save over a document that changed since it was read or written is refused unless confirmed |
| `RecoveryTracker` | Writes a ZIP copy and a small description shortly after a change; removes it when the document is saved or left on purpose; keeps it when the editor ends dirty |
| Lock file held while a copy is in use | A copy whose lock is free is offered for recovery, also across processes and after a killed server |

## Rules

`RuleEvaluator` is a pure function from the document to commands. Rules run from the least to the most specific
scope, so the more specific one wins; only real changes are issued, so applying twice changes nothing. The result
lives in the objects.

## From slides to pages

```text
Story ─> PageLayoutEngine ─> rectangles and warnings ─> PageRenderer ─> display list ─┬─> SvgWriter  (page view)
                                                         (reuses SlideRenderer)       └─> PdfExporter (SkiaSharp)
```

The layout engine is a pure function, tested with expected rectangles. The border of a slide is outside its surface.
The PDF writer shapes text with the same font files and the same HarfBuzz calls used for measuring, and places
every glyph; a test compares positions read from the file with those of the layout. Only `Server` knows the PDF
writer, through `IPdfExporter`.

## Copied slides

```text
other document ─> SlideCopier ─> self-contained Slide ─> SlideObject in this document ─> SlideRenderer (scaled, clipped)
                  (static state, styles and colors made local, files imported)          └─> PowerPoint: a group
```

Composing by hand adds no second editor: a sheet is an ordinary slide of paper size, and a copied slide is one more
kind of object, so moving, resizing, ordering, borders, undo, presentation and export work as for the others. The
copy is stored inside the object, with its own ids and no styles; the validator checks it as a document of its own
without styles, so a copy that depends on its surroundings cannot be stored. Its files are resources of the document.
`SlideSource` remembers the original; it is read only when the person asks, never on opening, and never from a
network path. `SlideArrangement` computes grid and flow positions with the page layout engine, and the free place
for a slide added by itself. The chosen source document is state of the editor, so the panel keeps it between
sheets; it is read again when its file changes. `RecentDocuments` keeps the paths used lately in a local file. A
slide dragged from the panel is dropped through a small browser interop that only turns the point into slide
coordinates.

## An assistant turn

```text
message + context ─> AssistantTurn ─> IAssistant (Agent Framework ─> model)
                           │                 │ tool calls, one at a time, at most 30 rounds
                           │                 └─> StoryTools ─> AssistantDraft (a copy: commands, validated)
                           └─> one CommandBatch(origin Assistant, base version) ─> DocumentSession.Execute
```

The tools reach only the draft: no files, network or code execution. A refused command goes back to the model as an
error. A failure or a stop discards the draft. The batch is checked against changes made meanwhile. Text from the
document is given to the model as data, with an instruction not to obey it; because that instruction cannot be
relied upon, what limits the damage is that the tools can only make undoable changes to the open document.

## Animations

`Timeline` computes the slide at a moment from the stored slide; it never changes the document. Unit 0 groups the
sequences that start on entering; each click sequence is a further unit; command sequences play alone. The
controller keeps only the unit and the start time, from a `TimeProvider` that tests replace. While something moves,
the presentation or the canvas asks for a new frame about 30 times a second; the frame goes through the normal
renderer. `Continuity` interpolates the frames of objects with the same name. Page view and PDF render
`Timeline.Static`.

## A script run

```text
request ─> consent (new code) ─> ProcessScriptRunner ─ files ─> ScriptWorker (job object: time, memory, one process)
                                                                    └─ ILanguage session, variable `story`
commands (JSON) <─ response, checked as untrusted input
commands ─> one CommandBatch(origin Script, base version) ─> DocumentSession.Execute
```

The worker receives a copy of the document as YAML and returns commands, never a document. It starts only after it
has been placed in the job, and gets a reduced environment without the settings of the application. File resources
cannot be added by a script.

## PowerPoint

The contract (`IPresentationConverter`, report) is in `Application`; only `Server` knows the implementation.

- Export writes the parts as XML (one theme, one master, one blank layout, a notes master when needed) in a package
  made by the Open XML SDK. Slides are fitted into one common size; the static state of animations is written.
- Import reads the XML of each slide with its layout and master. Position and formatting are resolved through the
  placeholder chain, theme colors and color map, and written on the objects: the new document does not keep
  layouts. One slide unit is one point.
- The file is untrusted: limits on size, parts, slides, objects, depth and picture size; DTDs refused; external
  references not followed; any failure becomes one message and leaves the open document as it was.

## Two hosts

Both show the same components of `UI` with the same services (`AddStoryPoint`). What differs:

| | Server | Desktop |
|---|---|---|
| Fonts and pictures of documents | HTTP endpoints | the web view's requests are answered by the application (`PageFiles`) |
| Microphone | the browser asks | allowed to the application's own page when the button is pressed |
| Full screen | the browser | the window follows the page |
| Closing with unsaved changes | the browser's question | a Windows dialog; the recovery copy is kept either way |
| Choosing files | a list and a name inside the workspace; downloads | `IFileDialogs`: the Windows pickers, any path |
| Title bar | the browser's | the editor's is the window's (`IWindowFrame`) |
| Script worker, PDF, PowerPoint, assistant, speech | the same | the same |

On the desktop the page reaches the top of the window and the system draws only the window buttons. The page reports
where its title bar and the bar's controls are, and the host declares them to Windows as the area that moves the
window and the areas that receive clicks; under a dialog or a presentation the whole bar receives clicks. The icon,
`wwwroot/appicon.svg`, is the single source of the program icon and of the page icon.

## Look and code editor

- `Styles/editor.css` is written with **Tailwind CSS** and compiled by an MSBuild step into the static asset
  `editor.css`, kept out of the repository. Components use the semantic `sp-*` classes defined there and may add
  utilities. The colour of the application is one group of theme variables.
- `CodeEditor` wraps **Monaco** (BlazorMonaco; all files served by the application, nothing from other sites). The
  host pages load its scripts. Text is read from the editor before it is stored, so that nothing typed is lost to
  events still on their way.
- All toolbar panels are in the page; the tabs only choose the visible one.

## Pictures

```text
turn: request_pictures ─> proposals in the draft ─> chat entry ─> user presses Generate
    ─> IImageMaker (FoundryImageMaker) ─> bytes checked as any picture ─> one batch per picture
```

The tool only records what to draw: spending money is the user's decision, like running code. The contract is in
`StoryKit.AI`, the adapter in `StoryKit.AI.AgentFramework`.

## Progress

The answer is streamed. `IAssistant` reports `ReplyEvent`s (words, a tool request being written) and the tools report
what they do; the controller keeps them as its state. Frequent pieces raise `Progressed`, which only the chat
listens to, at most about seven times a second, so that the whole editor is not drawn again for every word.

## Speech

```text
microphone ─ microphone.js + audio worklet ─ 16 kHz PCM, 100 ms pieces ─> ChatPanel ─> EditorController
    ─> ISpeechSession ─> Azure AI Speech ─ partial and final text ─> chat draft (sent only by the user)
```

The browser (or later the web view of the desktop application) only captures audio: the key and the SDK stay on
the .NET side. Results arrive on threads of the SDK; each listening round has a number, so that late results of an
abandoned round are ignored.

## Decisions

| Decision | Reason |
|---|---|
| YAML instead of XML and XSD | Owner decision. Validation is C# code with line and column. |
| YAML written from parser events and read strictly | Exact round trip of any text; no anchors, aliases or tags. |
| Line breaks computed in C# from font files | The same layout for editor, presentation and PDF. The SVG fixes each run with `textLength`. |
| DejaVu fonts (the proposal said Noto) | Static font files with their licence were available locally. |
| Gestures computed in C# on every pointer move (the proposal said preview in JavaScript) | One implementation of geometry and snapping, testable without a browser. Costs a round trip per move: acceptable on localhost, to revisit for remote use. |
| One JavaScript module, `editor.js` | Pointer, keyboard and the `contenteditable` surface only. The screen-to-slide mapping is frozen during a gesture. |
| Text editing: `contenteditable` inside the SVG, read back as runs tagged with their origin | Formatting stays in the C# model; paste is plain text. |
| Property bar of fixed height | The canvas must not move when the selection changes. |
| Every slide stays inside a section; deleting one keeps the reading order | Section order is presentation order. |
| Dialog texts are edited as drafts and saved by one command | Save and Cancel as asked by the requirements. |
| Drag and drop uses the browser events through Blazor | Only the data needed to start a drag is set in JavaScript. |
| A display list between the model and the outputs | SVG and PDF are two writers of the same drawing. |
| SkiaSharp for PDF | MIT (decision D3). |
| Images are decoded completely before reaching the PDF canvas | With SkiaSharp 4.158 a deferred image ends the process, for damaged files and for valid ones. It also bounds the pixel count. |
| In a grid, slides are centred in their cells | The alignment settings apply to flow rows only. |
| Presentation is a state of the editor, not a view | Ending it returns to the view used before; it cannot change the document. |
| Changes of a turn are applied at its end | One undo step and no partial state; the user sees them when the answer arrives. |
| Deleting needs no confirmation | Every change is undoable as one step. Exporting does need the user: the tool only offers a button. |
| Responses interface for Foundry | The configured GPT deployment accepts tools only there. |
| Agent Framework brings Microsoft.Extensions.AI 10.11 | The core `AI` project uses the same version. |
| Images served by content hash from `/_res/` with a sandbox policy | Documents may contain SVG. |
| Resource bytes kept in memory (the proposal said a working folder) | Simpler; limits very large documents. |
| A worker process per run, with a Windows job object (decision D4) | A script that loops, crashes or fills memory cannot take the editor with it. In-process execution cannot be stopped safely. |
| The worker returns commands as JSON | The same validation, undo and stale check as the editor and the chat. |
| Approval is remembered per language and source, per window and document | Asking again for unchanged code teaches people to click through. |
| Animation frames are computed on the server | One implementation of timing and geometry. Smoothness depends on the connection: acceptable on localhost. |
| PowerPoint parts written and read as XML, the SDK only for the package | Less code than the typed object model, tolerant of unknown content on import. Tests validate the output with the SDK validator. |
| Imported formatting is local, not shared styles or layouts | The document has no concept of layouts; the result looks the same and every property stays editable. |
| Exported text boxes are not PowerPoint placeholders | Inheritance from a layout would override the formatting. PowerPoint therefore does not know which text is a title. |
| Speech SDK on the server, not the JavaScript SDK in the page | No key or token reaches the client; one adapter for both hosts. Audio takes one more hop. |
| The desktop application records through its web view, not a native audio API | One capture path, already tested in the browser. |
| The desktop application targets `net11.0-windows10.0.19041.0` | MAUI requires the Windows flavour of the framework; still one target. |
| Desktop outside `StoryKit.slnx` | Building and testing the rest must not require the MAUI workload. |
| MAUI's own title band is hidden by finding its elements by name | MAUI offers no public switch. An update of MAUI may rename them: the desktop check then fails. |
| Standalone Tailwind program downloaded by the build, not npm | No Node or JavaScript tooling; the version and checksum are in the project. |
| `sp-*` classes composed with `@apply`, few utilities in markup | One place for the look; markup and browser checks do not change with it. |
| The run button waits until the code editor shows the code | Nothing can be approved that is not on screen; read-only code wraps, so no line is hidden to the side. |
| xunit.v3 on Microsoft.Testing.Platform (`global.json`) | Required by the .NET 11 `dotnet test`. |

## Security boundaries

Documents are untrusted input: limits and strict parsing in `Format`; safe relative paths; all document text escaped
in generated markup; workspace names are single path segments; the host listens on localhost, checks the `Host`
header and refuses non-loopback callers. Code in a document is executed only after the user has seen it and agreed,
in a limited process that is **not a sandbox**. Keys of the model service are read by the server from
configuration and are never sent to the browser, written to documents, passed to scripts in their environment or
logged by the application. A script can still read any file the user can, including the one that holds the keys.

## From a story

`StoryPoint.Stories` composes a presentation from the files of the other two applications, which it only reads
(through `StoryWords.Core` and `StoryImages.Core`). It changes the document with commands, so each step is one undo.
Slides are known by the id of their scene, and the picture of a scene is the item `scene-<id>` of the project of
pictures (`StoryScenes`, in `StoryImages.Core`): that is what lets everything be repeated.

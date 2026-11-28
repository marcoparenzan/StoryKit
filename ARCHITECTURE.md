# StoryPoint — Architecture (as implemented, phases 1 to 4)

## Projects

All under `src/`, prefixed `StoryPoint.`; one test project, `tests/StoryPoint.Tests`.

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
| `Rendering` | Display lists of slides and pages, style resolution, SVG writer, export contract | Model, Geometry, Text, Layout |
| `Export.Pdf` | PDF writer | Rendering; SkiaSharp |
| `Highlighting` | `ICodeHighlighter` with TextMate grammars | Rendering; TextMateSharp |
| `UI` | `EditorController`, Blazor components, one JavaScript module | Application, Rendering, Rules |
| `Server` | Blazor Server host and composition root | UI, Highlighting, Export.Pdf |

Only `UI` and `Server` know about Blazor.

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
| Images served by content hash from `/_res/` with a sandbox policy | Documents may contain SVG. |
| Resource bytes kept in memory (the proposal said a working folder) | Simpler; limits very large documents. |
| xunit.v3 on Microsoft.Testing.Platform (`global.json`) | Required by the .NET 11 `dotnet test`. |

## Security boundaries

Documents are untrusted input: limits and strict parsing in `Format`; safe relative paths; all document text escaped
in generated markup; workspace names are single path segments; the host listens on localhost, checks the `Host`
header and refuses non-loopback callers. Nothing in a document is executed.

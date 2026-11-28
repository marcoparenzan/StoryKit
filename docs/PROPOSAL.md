# StoryPoint — Phase 0 proposal

Date: 2026-11-28. Status: **approved** on 2026-11-28, with the changes recorded in [DECISIONS.md](DECISIONS.md).

> **Superseded:** the native format is YAML, not XML. Section 2 and every mention of XML or XSD are historical; see
> [format/FORMAT.md](format/FORMAT.md). The architecture as implemented is in [ARCHITECTURE.md](../ARCHITECTURE.md).

This proposal answers §23 of [Prompt-completo.md](../Prompt-completo.md) ("§n" below refers to that file) and follows [AGENT-PROMPT.md](../AGENT-PROMPT.md). Everything here is **planned**. The only things verified are listed in "What was verified" at the end.

## 0. Decisions needed from the owner

| # | Decision | Recommendation |
|---|---|---|
| D1 | Approve this proposal. | — |
| D2 | **Azure Speech SDK licence.** `Microsoft.CognitiveServices.Speech` is under Microsoft proprietary licence terms, not OSI. §19 asks for Azure AI Speech. | Accept it, isolated in `StoryPoint.Speech.Azure`, so nothing else depends on it. Needed only in phase 7. |
| D3 | **PDF library.** | SkiaSharp (MIT). Do not use PDFsharp 6.5.0 or later (AGPL-3.0), iText (AGPL) or QuestPDF (dual licence). |
| D4 | **Isolation of general-purpose scripts** (§17). | Separate worker process with a Windows Job Object first; then an AppContainer spike. Until the second step works, scripts run only in single-user mode, after explicit consent (section 8.3). Needed in phase 6. |
| D5 | **MAUI workload.** `dotnet workload list` shows no workload installed. | Install `maui-windows` when the desktop host starts. Until then it stays out of the default solution. I will not install it without a yes. |
| D6 | **Default AI provider and model** (§9). | Code against `IChatClient`; choose the provider by configuration. Tell me which one you have. Needed in phase 5. |
| D7 | **C# scripting adapter.** CodeSharp has no C# implementation yet (`CSSharp` is on its roadmap). | Write it in `StoryPoint.Scripting.CSharp`, shaped so it can move to the suite later. |
| D8 | **"All code in C#".** Interpreted as: application, tests, tools and samples in C#; no PowerShell or Python tooling. Two exceptions need a yes: (a) small JavaScript interop modules where only the browser can do the job (section 5.3); (b) PySharp stays as a scripting language offered to users, because §17 requires it. | Accept both. |

## 1. Solution structure

All code is C# on `net11.0`. `bin` and `obj` go to `D:\Dev\BuildArtifacts\StoryPoint\<Project>\`.

| Project | Contents | References | Phase |
|---|---|---|---|
| `StoryPoint.Model` | Immutable document model, ids, rich text, semantics, styles, layout settings, timelines | — | 1 |
| `StoryPoint.Geometry` | Units, rectangles, transforms, hit testing, snapping candidates | Model | 1 |
| `StoryPoint.Text` | Font resolution, substitution, shaping, line breaking, caret positions | Model, Geometry; HarfBuzzSharp | 1 |
| `StoryPoint.Commands` | Commands, validation, batches | Model, Geometry | 1 |
| `StoryPoint.Format` | XML, XSD, migrations, folder and ZIP packages | Model | 1 |
| `StoryPoint.Rendering` | Display list and SVG writer; `ICodeHighlighter` | Model, Geometry, Text, Layout, Animation | 1 |
| `StoryPoint.Highlighting` | Syntax highlighting adapter | Rendering; TextMateSharp | 1 |
| `StoryPoint.Application` | Document session, undo/redo, queries, operation catalog, platform service interfaces | Commands, Format, Layout, Rules, Rendering | 1 |
| `StoryPoint.Rules` | Semantic queries and rule evaluation | Model, Geometry, Commands | 2 |
| `StoryPoint.Layout` | Page layout engine | Model, Geometry | 4 |
| `StoryPoint.Export.Pdf` | Display list to PDF | Rendering; SkiaSharp | 4 |
| `StoryPoint.Animation` | Timeline evaluation, playback state, continuity | Model, Geometry | 6 |
| `StoryPoint.AI` | Tool definitions and agent context, framework-neutral | Application; Microsoft.Extensions.AI.Abstractions | 5 |
| `StoryPoint.AI.AgentFramework` | Orchestration | AI; Microsoft.Agents.AI | 5 |
| `StoryPoint.Scripting` | Script host, script object model, worker protocol | Application; CodeSharp | 6 |
| `StoryPoint.Scripting.CSharp` | `ILanguage` over Roslyn scripting | CodeSharp; Roslyn | 6 |
| `StoryPoint.ScriptWorker` | Executable that runs scripts out of process | Scripting, adapters, PySharp.CodeSharp | 6 |
| `StoryPoint.Interop.Pptx` | Import, export, loss report | Model, Geometry; DocumentFormat.OpenXml | 7 |
| `StoryPoint.Speech` | Recognizer and audio capture contracts | — | 7 |
| `StoryPoint.Speech.Azure` | Azure adapter | Speech; Speech SDK | 7 |
| `StoryPoint.UI` | Razor Class Library: editor, grid, page view, presentation, dialogs, chat | Application, Rendering, AI, Speech | 1 |
| `StoryPoint.Server` | Blazor Server host, composition root | UI and adapters | 1 |
| `StoryPoint.Desktop` | .NET MAUI Blazor Hybrid host (separate solution filter) | UI and adapters | after D5 |

Changes with respect to AGENT-PROMPT section 4: added `Text`, `Application`, `Highlighting`, `ScriptWorker`; framework and vendor adapters are separate assemblies, so that tools stay independent of the agent framework (§9). `Format` and `Layout` do not depend on `Commands`. Projects are created in the phase that needs them, with one xUnit project each. Nothing below `UI` references Blazor; only hosts reference platform-specific adapters. An architecture test checks both rules.

The PySharp adapter is not rewritten: the suite already ships `PySharp.CodeSharp`.

## 2. Document model and XML format

Format as implemented: [format/FORMAT.md](format/FORMAT.md), with a [sample](format/sample/story.yaml). The original XML sample covered sections, two slide aspects, mixed text runs, image, shape, line, group, code block with role and relation, description and notes, a rule, an animation, a continuity id and a page layout with a break.

### 2.1 Model

Immutable C# records with immutable collections. A change produces a new document that shares the unchanged parts. This gives cheap undo and atomic batches (section 4).

```text
Story
├─ Metadata (title, default slide size)
├─ Resources[]                  id, kind, relative path, media type, SHA-256
├─ Styles                       palette colors, text, shape and slide-border styles
├─ Rules[]                      scope, prompt, structured actions or script reference
├─ Scripts[]                    language, inline source or resource
├─ Presentation                 background color or image
├─ Layout                       page, grid | flow, per-slide placements
└─ Sections[]                   name, collapsed, break behaviour
   └─ Slides[]                  own size, background, border, description, notes, static state
      ├─ Objects[]              Text | Image | Shape | Line | Group | Code   (order = z-order)
      │  └─ Semantics           role, level, description, tags, relations
      ├─ Transition             continuity
      └─ Timeline               sequences → steps (serial) → animations (parallel) → keyframes
```

- **Every slide belongs to a section.** A new document has one section; the UI hides the header while there is only one. Slide order is section order, then position.
- **Roles, tags, relation types, geometry names and easing names are open tokens** with a well-known list in code. Unknown values are preserved. This leaves room for narrative models later without adding them now (§ Objective).
- **Styles:** an object names a style and may override single properties. Resolution order: defaults → style → local value. Colors may point to the palette.
- **Groups:** children use coordinates relative to the group origin. Resizing a group rewrites the children in one command; there is no stored scale factor, so rotated children are never skewed by a hidden transform.
- **Placement** (size on the page, break before a slide) lives in `Layout`, not in the slide, so page composition cannot change slide coordinates (§4).

### 2.2 XML rules

- Namespace `urn:storypoint:document`; root attribute `formatVersion`. UTF-8. Invariant culture; numbers written in round-trip form.
- Ids are `xs:ID`: a type prefix plus a random part, generated once and never reused. References are `xs:IDREF`, so the validator finds dangling ones.
- Text runs keep significant whitespace (`xml:space="preserve"`). Code is stored with LF line ends. Characters not allowed in XML are rejected by command validation, not at save time.
- DTD processing is prohibited. Limits on file size, entry count and expanded size protect against hostile packages.

The draft XSD does not yet cover checks that XSD 1.0 cannot express, which code must make: a reference points to the right *kind* of element, `..` in paths, exactly one of inline source or resource, grid or flow consistency, and keyframe order.

### 2.3 Versions and migrations

Load: parse → read `formatVersion` → apply the chain `IMigration { From; To; Apply(XDocument) }` → validate against the XSD of the current version → map to the model. Errors carry file, line and column. A document from a **newer** version is refused with a message, never opened partially. Opening a migrated document marks it unsaved; the original is changed only when the user saves.

### 2.4 Folder and ZIP

```text
my-story/                       my-story.storypoint  (ZIP with the same entries)
├─ story.xml
└─ resources/
   ├─ images/  ├─ fonts/  ├─ media/  └─ code/
```

- Paths are relative, use `/`, and may not be absolute or contain `..`. Resolution goes through one `IResourceSource` implemented for folders and archives.
- Files in the package that no resource lists are **preserved** on save.
- Saving writes to a temporary sibling and then replaces the target, so a failed save keeps the previous version. For folders, new resources are written first and `story.xml` is replaced last.
- Equivalence test: folder → ZIP → folder gives the same normalised XML and the same file hashes.
- Credentials never appear in a package (§2).

## 3. Units, geometry and text

### 3.1 Three levels (§4)

| Level | Unit | Stored |
|---|---|---|
| Slide surface | slide unit (su), unitless; 960 × 540 is the landscape preset | slide `width`, `height`; object coordinates |
| Presentation screen | device pixels | nothing; uniform scale and centering, rest filled with color or image |
| Page | points (1/72 in); the UI shows millimetres | page size, margins, gaps, placement width |

A slide on a page has `scale = placementWidth / slideWidth` (smaller of the two ratios in grid cells). Font sizes and stroke widths are in su, so they scale with the slide. 960 su matches the width in points of a 13.33 in PowerPoint slide, which makes PPTX conversion direct.

Presets: landscape 960 × 540, square 720 × 720, portrait 540 × 960, tall narrow 360 × 960, custom. Rotation is in degrees, clockwise, around the object center. Changing aspect opens the dialog of §4: keep, scale proportionally, or ask the AI (disabled until phase 5).

### 3.2 One text layout for every output

Line breaks must not differ between browser, desktop and PDF, so **C# decides them**:

1. `StoryPoint.Text` resolves fonts and shapes runs with HarfBuzz from the font file.
2. It breaks lines, applies alignment, lists and spacing, and returns positioned lines.
3. Renderers only draw those positions. The browser receives the same font files through `@font-face`, and each run is written with a fixed start and `textLength`.

**Fonts.** Resolution order: embedded in the document → bundled with the application (Noto Sans, Noto Serif, Noto Sans Mono, OFL-1.1) → installed on the host (flagged as not portable) → substitution table. The requested family is always kept in the XML; the UI lists substitutions. Only fonts that are allowed to be distributed are embedded or served to a browser; the user confirms this when adding one.

**First-version limits:** line breaking covers spaces, hyphens, explicit breaks and CJK ideographs, not the full Unicode UAX #14. No right-to-left or vertical text, no hyphenation dictionary.

## 4. Command system

```csharp
public interface ICommand
{
    CommandResult Apply(Story story);          // new story and touched ids, or errors
}

public sealed record MoveObjects(ImmutableArray<ObjectId> Targets, double Dx, double Dy) : ICommand { ... }

public sealed record CommandBatch(string Label, ChangeOrigin Origin, ImmutableArray<ICommand> Commands, long? BaseVersion);
```

- **One door.** UI, scripts, rules and AI send a `CommandBatch` to `DocumentSession.Execute`. Nobody else replaces the current document. Commands are serializable (System.Text.Json, source generated), which also gives the worker protocol and the AI tool schemas.
- **Validation** is part of `Apply`: ids exist, values are in range, references stay valid. After the last command the batch checks document invariants.
- **Atomicity:** commands apply in order to a local value. Any error discards it; the current document never changes partially.
- **New ids are part of the command**, so later commands in the same batch can refer to them.
- **Undo/redo** keeps earlier document values (default 200 steps). One batch is one step. Resource bytes are stored once by hash in a per-user working folder, so undo never needs to restore files.
- **Version** is a counter that increases on every change, including undo.
- **Stale requests (§9):** the session records, per entity, the version of its last change. A batch with `BaseVersion` is rejected if anything it reads or writes, or a container of it, changed later. The error says what changed; the agent reads again and retries. Unrelated edits do not block it.
- **Unsaved changes:** the current value differs from the last saved value. Closing, opening and creating ask for confirmation.
- One writer at a time per session. A drag or a text edit becomes one batch when it ends.

## 5. Rendering

### 5.1 Choice: SVG

| Option | For | Against |
|---|---|---|
| **SVG** (recommended) | Same coordinate system as the model; any aspect and zoom without loss; DOM hit testing; Blazor can diff it; text can be placed exactly | Many nodes on very full slides |
| HTML/CSS | Easy rich-text editing | The browser decides line breaks; rotation and lines are awkward; PDF would differ |
| Canvas | Fast with many objects | Redraw and hit testing by hand, JavaScript heavy, poor accessibility |

### 5.2 Pipeline

`Story + slide + animation state → RenderModel (display list: path, image, text line, group with transform, opacity, clip) → backend`.

Two backends: an SVG writer (editor, thumbnails, page view, presentation) and a Skia writer (PDF). Selection handles, guides and warnings are a **separate overlay layer** that is not part of the render model, so they cannot appear in presentation or exports (§5). Thumbnails and pages reuse the same render model, cached by slide value.

### 5.3 JavaScript interop (the only non-C# code, see D8)

| Module | Why the browser is needed |
|---|---|
| pointer | Drag and resize preview without a server round trip per move; sends one result to C# |
| text-input | In-place editing overlay (`contenteditable`) with IME and selection |
| files | Blob URLs for resources (same code in Server and Hybrid), download, clipboard |
| screen | Fullscreen, viewport size |
| audio | Microphone capture (phase 7) |

Rules and geometry stay in C#: at drag start C# sends the snapping candidates; the module only picks the nearest; C# validates the final command. While a text box is being edited, the browser wraps the text, so line breaks can differ slightly until the edit is committed. This is a known risk to evaluate in phase 1.

## 6. Server and Hybrid

```text
            StoryPoint.UI (Razor Class Library)
                        │
            StoryPoint.Application ── core libraries
              ▲                    ▲
   StoryPoint.Server        StoryPoint.Desktop
   Blazor Server            MAUI + BlazorWebView
```

| Interface | Server | Desktop |
|---|---|---|
| `IDocumentStore` (browse, open, save) | Folders under a configured workspace root; ZIP upload and download by streaming | Native pickers, any user path |
| `IWindowService` (fullscreen, close guard) | Browser APIs | MAUI window |
| `IClipboardService` | Browser clipboard; internal format for objects | Platform clipboard |
| `IFontSource` | Bundled and document fonts, optionally server fonts | Adds installed fonts |
| `IAudioCapture` | Browser microphone | Native or WebView microphone (spike) |
| `ISecretSource` | Configuration, user secrets, environment | Platform secure storage |
| `IScriptRunner` | Worker process | Worker process |

Server defaults: **single user, bound to localhost**, no authentication. Exposing it to a network or several users is not supported in this plan. Each browser circuit owns one `DocumentSession`; a document already open for writing opens read-only elsewhere. A recovery copy is written periodically to the per-user data folder, so a lost circuit does not lose work.

## 7. Page layout engine (§13–§15)

A pure function: `Layout(story) → pages[ placements ], warnings`. Same input, same output. Used by the page view and by PDF export.

Footprint of a slide on the page = content size plus the border width on each side. The border is **outside** the content, so it never covers it or changes internal coordinates.

Requested break before a slide = the stronger of its own `breakBefore` and, for the first slide of a section, the section's. `page` beats `row`. A break at the start of an empty page or row has no effect, so there are no blank pages. Empty sections have no effect.

**Flow**

```text
content = page minus margins
for each slide in document order:
    width  = placement width ?? default width;  height = width × aspect
    if break = page and the page or row is not empty: close row, close page
    else if break = row, or the row is not empty and rowWidth + gapX + width > content.width: close row
    add the slide to the row
close row, close page

close row:
    rowHeight = tallest slide in the row
    if the page has rows and used + gapY + rowHeight > content.height: close page
    place the row; apply horizontal alignment and vertical alignment inside the row
```

A slide wider or taller than the content area is placed alone, at its requested size, with an **overflow warning**. Nothing is shrunk or reordered silently (§14). Comparisons use a small tolerance to avoid breaks caused by rounding.

**Grid:** `rows × columns` equal cells. Each slide is fitted inside its cell (aspect kept, border included) and centered. Individual widths are ignored in this mode and kept in the file. `row` moves to the next grid row, `page` to the next page.

Tests are golden files: input document → expected rectangles and warnings.

## 8. Adapters

### 8.1 AI (§9)

`StoryPoint.AI` exposes functions over `Application` as `AIFunction` descriptions; `AI.AgentFramework` runs the conversation.

| Group | Tools |
|---|---|
| Read | outline, get slide, get selection, search by role/type/language/tag/section, get layout, get warnings |
| Slides and sections | create, duplicate, delete, move, resize, set title, background, border; section operations |
| Objects | create, update, delete, group, align, distribute, set semantics and relations |
| Content | set description, set notes, apply or save rules |
| Layout | set page, mode, placements, breaks |
| Scripts and animation | create or edit, play; **running a script needs user confirmation** |
| Output | export PDF or PPTX; the user confirms the target |

The context sent with each turn: current slide, selection, section, page, layout settings, document version. The tools of one turn work on a staging copy and are committed as **one batch** at the end, then shown; an error commits nothing. Chat history is stored in the user data folder, not in the document. Text found inside a document is treated as data, never as instructions. With no provider configured, the chat says so. Tests use a fake `IChatClient` with scripted tool calls; real-provider tests are opt-in.

### 8.2 Speech (§19)

`ISpeechRecognizer` (start, stop, partial and final events, errors) fed by `IAudioCapture` (16 kHz, 16-bit mono PCM). In Server the browser captures audio and streams it to the server, where the SDK pushes it to Azure: keys never reach the client. The transcript is an editable draft; sending is explicit. No account, endpoint or key is invented; unset configuration disables the button with an explanation. A fake recognizer covers tests.

### 8.3 Scripting (§17)

**Contract: CodeSharp.** It fits "adapters behind a common contract" and already has a PySharp adapter. What it does not provide, and how this plan covers it:

| Gap | Handling |
|---|---|
| No script context | Inject one object, `story`, with `SetVariable`; it exposes document, section, slide, object and playback APIs and records commands |
| C# has no adapter | `StoryPoint.Scripting.CSharp` over Roslyn; `story` is a typed global; `SetVariable` for other names is a point to verify |
| PySharp cannot cancel a running script | The worker process is killed on timeout or on Stop |
| PySharp has no separate error stream and does not honour input | Errors arrive as diagnostics; no interactive input |

Verified in the sources: `PySharp.CodeSharp` `0.1.0-net11-preview.1` depends on `PySharp.Interpreter` `2.6.1-net11-preview.4` and `CodeSharp` `0.1.0-net11-preview.1`; it declares `Check`, `Evaluate` and `Variables`.

**Execution model.** `Application → pipe → ScriptWorker`. The worker gets a snapshot of the affected part of the document and returns commands; the host validates them and applies them as one undoable batch. The worker never touches the live document or the package.

**What isolation really gives.** PySharp scripts can load .NET assemblies (`import clr`) and C# scripts can call any .NET API, so language-level restrictions are not a boundary.

| Level | Protects against | Does not protect against |
|---|---|---|
| 1. Process + Job Object (time, memory, no child processes) | Crashes, endless loops, memory exhaustion of the application | **Reading or writing the user's files, network access** |
| 2. Level 1 + Windows AppContainer without capabilities | Also files outside granted folders, and the network | Needs a spike; Windows only |

Opening a document never runs code. Before the first run of a script the user sees the code and consents. With level 1 only, the UI says that a script has the user's rights. On Linux, or with several users, general-purpose execution stays disabled until a container-based runner exists. Declarative animations run no code.

### 8.4 PPTX (§20)

Open XML SDK. Export fits each slide proportionally into one common size with the chosen background. Both directions return a report of items lost, adapted or ignored, shown before the file is accepted. Text, images, shapes, backgrounds, notes and sections are mapped to editable elements. Rules, semantics, scripts, page layout and most animation data are lost, and the report says so. Import creates a new native document; export never changes the open one.

## 9. Libraries and licences

Versions and licences read from nuget.org on 2026-11-28 (latest stable). None is added yet. All target `netstandard` or .NET versions usable from `net11.0`.

| Package | Version | Licence | Purpose | Risks / notes |
|---|---|---|---|---|
| SkiaSharp (+ Linux native assets) | 4.158.0 | MIT | PDF writing, image work | New major version; verify PDF text and font subsetting |
| HarfBuzzSharp | 15.0.0 | MIT | Text shaping | Native binaries per platform |
| TextMateSharp, .Grammars | 2.0.5 | MIT | Syntax highlighting | Depends on native `Onigwrap`; grammar notices to collect; its licence not yet read |
| DocumentFormat.OpenXml | 3.5.1 | MIT | PPTX | Low level; mapping is our work |
| Markdig | 1.6.0 | BSD-2-Clause | Chat message formatting | Optional |
| Microsoft.Extensions.AI | 11.0.1 | MIT | Provider-neutral AI | — |
| Microsoft.Extensions.AI.OpenAI | 11.0.1 | MIT | One provider adapter | Depends on D6 |
| OllamaSharp | 5.5.2 | MIT (licence file) | Local provider, optional | Depends on D6 |
| Microsoft.Agents.AI | 1.28.0 | MIT | Orchestration (required by §9) | Pulls preview-era companions; check on adoption |
| Microsoft.CognitiveServices.Speech | 1.53.1 | **Microsoft proprietary** | Speech to text (§19) | **Needs approval (D2)** |
| Microsoft.CodeAnalysis.CSharp.Scripting | 5.12.0 | MIT | C# scripting | The suite uses 5.9.0; large dependency |
| CodeSharp, PySharp.CodeSharp | 0.1.0-net11-preview.1 | MIT | Scripting contract, Python | Local feed previews |
| Microsoft.Maui.Controls, WebView.Maui | 11.0.10 | MIT | Desktop host | Needs workload (D5) |
| xunit.v3 | 4.0.3 | Apache-2.0 | Tests | — |
| Microsoft.NET.Test.Sdk | 18.12.0 | MIT | Tests | — |
| bunit | 2.15.2 | MIT | Component tests | — |
| PdfPig | 0.1.16 | Apache-2.0 | Tests only: read exported PDFs | — |
| Microsoft.Playwright | 1.65.1 | MIT | Browser tests | Downloads browsers: ask first |
| Noto fonts | to pin | OFL-1.1 | Bundled fonts | Include the licence text |

**Rejected**

| Package | Reason |
|---|---|
| PDFsharp 6.5.0 | **AGPL-3.0-only** (6.2.4 was MIT; staying on an old version is not recommended) |
| iText 9.8.1.1 | AGPL |
| QuestPDF 2026.9.2 | Dual community / commercial licence |
| ShapeCrawler 0.82.0 | No licence declared in the package metadata; adds Magick.NET |

PPTX **rendering** needs no library: PPTX is only converted. PDF import is out of scope. Transitive licences will be checked when each package is added.

## 10. Limits, risks and plan

### 10.1 Known limits of the first versions

- Simplified line breaking; no right-to-left or vertical text (3.2).
- Server host is single user on localhost.
- PDF is static; no tagged PDF; no print.
- PPTX conversion is lossy.
- No collaboration, charts, embedded objects, macros, audio or video (§23).

### 10.2 Risks

| Risk | Mitigation |
|---|---|
| SVG text differs from the PDF | Fixed positions from one layout; compare extracted PDF positions with the layout in tests |
| Editing overlay wraps differently | Evaluate in phase 1; fallback is a custom caret driven by `Text` |
| Blazor Server latency during manipulation | Local preview in the pointer module; one command per gesture |
| Large documents (memory, rendering) | Shared immutable values, virtualised thumbnails, per-slide cache; measure with 200 slides in phase 2 |
| Script isolation weaker than expected | Section 8.3: state the level in the UI; keep execution optional |
| Preview packages of the suite change | Pin exact versions; adapter tests |

### 10.3 Phases and acceptance

Each phase ends with a clean build, green tests, updated documents, a local commit and a report.

| Phase | Delivers | Acceptance |
|---|---|---|
| 1 Document and editor | Model, Geometry, Text, Commands, Format, Rendering, Application, UI, Server | Lossless folder ↔ ZIP round trip; validation errors with location; migration v0 → v1; failed batch leaves the document unchanged; undo/redo property tests; editor used in a real browser |
| 2 Sections, descriptions, semantics | Reorder grid, dialog, metadata, queries, deterministic rules | Move across sections is one undo step; both section deletion choices; queries return the expected objects; rule result renders without AI |
| 3 Presentation | Full screen, keyboard, letterboxing | Mixed aspects without distortion; no editing controls; tried in a browser |
| 4 Page view and PDF | Layout engine, page view, PDF | Golden layouts for grid, flow, breaks, overflow; PDF page count, size and positions match the view; no notes in the PDF |
| 5 AI chat | Tools, orchestration, dialogs that need AI | Scripted fake model; one turn is one undo step; stale batch rejected; unconfigured state explained |
| 6 Scripting and animations | Worker, adapters, timeline, continuity | Opening runs nothing; timeout kills the worker; script changes are undoable; replay leaves stored coordinates unchanged; PDF uses the chosen state |
| 7 PPTX and speech | Conversion with report, speech input | Generated PPTX passes Open XML validation; import creates a new document; fake recognizer pipeline; real recognition and opening in PowerPoint reported as tested or not |

Desktop Hybrid joins as soon as D5 is decided, and from then on each phase is checked on both hosts.

## What was verified for this proposal

- SDK `11.0.100`; no workload installed.
- CodeSharp contract sources and documents; PySharp embedding documentation, `PyEngine` and the `PySharp.CodeSharp` adapter source; its package dependencies in the local feed.
- Package versions and licences in section 9, from nuget.org; licence files of QuestPDF, OllamaSharp and the Speech SDK read from the packages.
- At approval time a draft XSD and an XML sample validated; both were later replaced by the YAML format and its tests.

**Not verified:** any API of SkiaSharp 4, HarfBuzzSharp, TextMateSharp, Agent Framework or the Speech SDK; no prototype or spike was run.

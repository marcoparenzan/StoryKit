# Task for another GenAI: build StoryPoint, a programmable editor for presentations and visual stories

You are a senior .NET architect and developer. You will design and build **StoryPoint**, an editor for presentations and visual stories (slides, comic-like page layouts, animations, scripting, full control from an AI chat) on .NET 11, C# and Blazor.

Repository: `D:\Dev\MarcoParenzan\StoryPoint`. Phases 1 to 7 are implemented except speech input (see `ROADMAP.md`); owner decisions that override the specification are in `docs/DECISIONS.md`. The specifications are:

- `Prompt-completo.md` — the consolidated requirements (Italian, 23 sections, dated 2026-11-28). **This is the authoritative specification.** Read it in full before doing anything. Where this file and `Prompt-completo.md` disagree on a requirement, `Prompt-completo.md` wins; this file adds the working method, the order of work and the owner's rules.
- `Prompt-completo.txt` — identical content in plain text. Ignore it.
- `LEGGIMI.txt` — a short note on the archive.

Below, "§n" refers to section n of `Prompt-completo.md`.

---

## 1. Owner's rules (they override your defaults)

- **All code in C#** (owner's request, 2026-11-28): application, tests, tools and samples. Repository tooling is written as C# file-based apps (`dotnet run --file ops/X.cs`), not PowerShell or Python. JavaScript only as small interop modules where only the browser can do the job (§1), pending confirmation (decision D8 in `docs/PROPOSAL.md`). PySharp remains a scripting language offered to users (§17).
- **Language.** Talk to the owner in Italian. Write code, code comments, documentation, commit messages and file names in English.
- **Target.** `net11.0` only. No retargeting, no multi-targeting. The installed SDK is `11.0.100`.
- **Licence.** MIT, `Copyright (c) 2026 Marco Parenzan`. Add a `LICENSE` file.
- **Generated output goes to `D:\Dev\BuildArtifacts`**, never inside the repository. Redirect `bin` and `obj` per project from `Directory.Build.props` (e.g. `D:\Dev\BuildArtifacts\StoryPoint\<Project>\bin|obj`). Logs: `D:\Dev\BuildArtifacts\logs`. Scratch: `D:\Dev\BuildArtifacts\tmp`. Never delete anything there: move it to `D:\Dev\BuildArtifacts\trash` and say so.
- **NuGet.** The only local feed is `D:\Dev\NuGetLocalFeed` (already in the user-level `NuGet.Config`). Do not create other feeds and do not leave `.nupkg` files in the repository. If you pack something, a change in content needs a new version `x.y.z-net11-preview.n` (check the feed first: `dotnet pack` silently overwrites).
- **Do not publish** (nuget.org, Marketplace), **do not push**, do not install global tools, workloads or extensions without asking. If you install anything, say exactly what.
- **Git.** The folder is a git repository on branch `main` (create it if it is missing). Commit locally with the global git identity (never another address). Commit after each verified increment. No remote.
- **Credentials** never go in the repository, the document format or client code. Use user secrets / environment variables / configuration, and placeholders that fail clearly when unset. Never invent Azure endpoints, keys or account names (§9, §19).
- **Documentation stays current as you go.** Each project root keeps: `README.md`, `USAGE.md` (installation first), `ARCHITECTURE.md`, `ROADMAP.md`, `OPENPOINTS.md`. Update them in the same commit as the code they describe.
- **Report faithfully.** Say what failed, what was skipped, what was not tested. Never claim a UI works if you did not run it and look at it. Always separate *implemented and tested* from *implemented, not tested* from *planned* (§23).

---

## 2. What you are building (summary — details in the spec)

A visual document whose objects have **meaning**, not just geometry:

- **Native format (§2, changed by the owner to YAML, see `docs/DECISIONS.md`):** a folder with one main `story.yaml` plus resources (images, fonts, media, code files). The same structure saved as ZIP is equivalent. YAML is the source of truth. Stable ids, relative paths, explicit format version, validation with line and column, migrations, lossless round trip.
- **Three independent geometric levels (§4):** slide surface (each slide has its own size and aspect), presentation screen (one slide at a time, letterboxed), page (A3/A4/A5/custom, many slides per page, comic-strip "tavole"). Document units are independent of screen pixels. Resizing a slide on a page never changes its internal coordinates.
- **One command system (§9):** the editor UI, scripts and the AI agent all modify the document through the same validated, undoable commands. A composite operation (from AI or script) is one undo step and leaves no partial state on failure.
- **Semantics instead of templates (§7, §8):** every object has visual type, functional role (title, subtitle, body, caption, explanation, code example…), hierarchy level, semantic description, tags and relations ("this text explains that code block"). Reusable rules/prompts apply to objects by role across slides, sections or the whole document. After a rule is applied, the result is stored in the objects: the document renders without calling the AI.
- **Descriptions and notes (§10):** a slide's description is first-class (create an empty slide, describe it, then generate it; or describe an existing slide). Edited in a dialog, never in permanent side panels. Never shown in presentation or standard PDF. No automatic regeneration on text change.
- **Three main views (§22):** single-slide editor, section/thumbnail reorder grid, page view (layout editor and PDF preview). Plus full-screen presentation mode (§12) and a collapsible chat area.
- **Page layout engine (§13–§15):** regular grid or flow layout with per-slide sizes, explicit row/page breaks, per-section behaviour (continue / new row / new page), overflow warnings, never silent reordering. Slide borders on the page are distinct from object borders.
- **Code (§16):** displayed code (syntax highlighting, line numbers, highlighted ranges, overflow) vs executable code, linked by an explicit run action.
- **Scripting (§17):** PySharp and C# scripting behind a common contract. Opening a document never runs code. General-purpose execution needs a separate environment with limits; loading a separate assembly is **not** isolation.
- **Animations (§18):** declarative, stored in the document (targets, properties, keyframes, duration, delay, easing, sequence/parallel, triggers); move, resize, rotate, opacity first. Playback state is separate from persistent state. Continuity ids across consecutive slides. PDF uses a chosen static state (initial, final, instant).
- **AI chat (§9):** Microsoft Agent Framework orchestrates; application tools are independent of framework and provider. The agent knows current slide, selection, section, page and layout configuration. Responses are checked against the current document version.
- **Azure Speech STT (§19):** configurable, no invented account. Partial and final transcripts become an editable draft before sending. In Blazor Server the microphone belongs to the user's browser.
- **PPTX import/export (§20):** lossy by design, with a report of what was lost/adapted/ignored. Import creates a new native document; export never modifies the open one. No PowerPoint installation required. Never rasterise every slide as the default.
- **PDF export (§21):** same layout as the page view; static; no notes/descriptions; no direct printing; no PDF import.
- **Out of scope now (§23):** real-time collaboration, comments/reviews, charts/SmartArt, embedded objects, PowerPoint macros, audio/video, direct printing, PDF import, and any specialised model for characters, plots, balloons or narrative chapters (but keep the model extensible).

---

## 3. Existing pieces you must reuse (verify, do not guess)

The owner's Science suite lives in `D:\Dev\Science`. Two parts are directly relevant:

- **CodeSharp** (`D:\Dev\Science\CodeSharp`, package `CodeSharp 0.1.0-net11-preview.1` in the local feed): the common language contract of the suite — `ILanguage`, `ILanguageSession` (`CheckAsync`, `RunAsync`, `EvaluateAsync`, variables), `SourceText`, `Diagnostic`, `ExecutionResult`, `SessionOptions`, `LanguageCapabilities`, `LanguageRegistry`. **Use it as the scripting contract of §17** instead of inventing a new one, unless you find a concrete reason it does not fit; if so, write the reason in `OPENPOINTS.md` and ask before diverging. Read its `README.md`, `ARCHITECTURE.md` and `USAGE.md`.
- **PySharp** (`D:\Dev\Science\PySharp`): a Python interpreter in .NET. Packages in the feed include `PySharp.Interpreter` (latest seen: `2.6.1-net11-preview.4`) and the adapter `PySharp.CodeSharp 0.1.0-net11-preview.1`. Embedding (run code, capture output, exchange data, inject .NET objects) is documented in `PySharp\README.md` ("Embedding the engine in a .NET app") and `PySharp\USAGE.md`. §17 says: **do not invent PySharp APIs** — read the docs and the source before writing the adapter. Check the feed for the newest versions when you start.

Do not modify the Science repositories. If you find a bug or a missing API there, record it in StoryPoint's `OPENPOINTS.md` and tell the owner.

For other libraries (Microsoft Agent Framework, Azure Speech SDK, OpenXML, PDF rendering, syntax highlighting) check the current package names, versions and licences on NuGet before adopting them. Do not rely on memory. **Any commercial or non-OSI licence (including "community" licences with revenue thresholds) must be listed and approved by the owner before you add the dependency** (§20).

---

## 4. Proposed solution structure (adjust in phase 0 if you have reasons)

```text
StoryPoint/
  Directory.Build.props        net11.0, nullable, implicit usings, bin/obj -> D:\Dev\BuildArtifacts\StoryPoint\...
  StoryPoint.slnx
  LICENSE  README.md  USAGE.md  ARCHITECTURE.md  ROADMAP.md  OPENPOINTS.md
  docs/specs/                  move Prompt-completo.md here (keep it unchanged), plus format/XSD docs
  src/
    StoryPoint.Model           document, sections, slides, objects, semantics, styles, animations. No Blazor, no AI, no PPTX.
    StoryPoint.Geometry        units, transforms, text measurement contract, shared by every view and exporter
    StoryPoint.Commands        command bus, validation, undo/redo, transactions (composite = one undo step)
    StoryPoint.Format          YAML read/write, validation, versioning and migrations, folder <-> ZIP packaging
    StoryPoint.Layout          page layout engine: grid, flow, breaks, per-section rules, overflow detection
    StoryPoint.Rules           semantic rules and queries (by role, type, language, tag, slide, section)
    StoryPoint.Rendering       render model shared by editor, presentation and exporters
    StoryPoint.Animation       timeline model, playback state separate from persistent state
    StoryPoint.Scripting       host on top of CodeSharp; adapters: PySharp, C# scripting
    StoryPoint.AI              tool definitions over Commands/Rules/Layout; Microsoft Agent Framework adapter
    StoryPoint.Speech          STT contract; Azure Speech adapter; platform audio capture behind an interface
    StoryPoint.Export.Pdf
    StoryPoint.Interop.Pptx    import/export with loss report
    StoryPoint.UI              Razor Class Library: editor, reorder grid, page view, presentation, dialogs, chat
    StoryPoint.Server          Blazor Server host
    StoryPoint.Desktop         .NET MAUI Blazor Hybrid host (BlazorWebView)
  tests/
    StoryPoint.*.Tests         xUnit, one per library; UI tests with bUnit where useful
  samples/                     small native documents (folder and .zip) used by tests and demos
```

Dependency direction: `Model` ← `Geometry` ← `Commands` ← (`Format`, `Layout`, `Rules`, `Animation`) ← (`Rendering`, `Scripting`, `AI`, `Export.*`, `Interop.*`) ← `UI` ← hosts. Nothing below `UI` references Blazor. Platform-dependent services (file access, windows, audio capture, clipboard) are interfaces implemented in the hosts (§1).

Note about MAUI: building `StoryPoint.Desktop` needs the MAUI workload. **Do not install workloads yourself.** Check with `dotnet workload list`; if it is missing, ask the owner, and meanwhile keep the desktop host out of the default build (separate solution filter) so the rest builds and tests.

---

## 5. Order of work

Work in **verifiable increments** (§23). At the end of each phase: build clean (no warnings you introduced), all tests green, docs updated, local commit, and a short report to the owner in Italian. **Stop and wait for the owner's approval after phase 0** and whenever a decision below is marked *ask*.

### Phase 0 — Proposal (no production code)

Write `docs/PROPOSAL.md` covering exactly the items §23 asks for:

1. Solution structure and dependency graph (refine section 4).
2. Document model and **YAML format**: a complete sample document (sections, slides of different aspects, text with mixed runs, image, shape, group, code block with role and relation, description and notes, a rule, an animation with continuity id, page layout with a break). Versioning and migration strategy. Folder vs ZIP equivalence and resource resolution.
3. Units and the three geometric levels; how text measurement stays consistent across browser, desktop and PDF (§1, §6), including missing-font substitution.
4. Command system: command shape, validation, transactions, undo/redo, versioning of the document for stale AI responses (§9).
5. Rendering approach for the editor (SVG vs HTML/CSS vs canvas — recommend one, with reasons) and how presentation and exporters share it.
6. Server/Hybrid architecture and the platform service interfaces.
7. Layout engine algorithm (grid, flow, breaks, sections, overflow).
8. Adapters: AI (Agent Framework, tool list), Speech, Scripting (on CodeSharp), with the security model for execution (§17).
9. Libraries and licences: a table with package, version, licence, purpose, risks. Flag anything commercial.
10. Known limits, risks, and the implementation plan with phases and acceptance tests.

Ask the owner to approve the proposal before phase 1.

### Phase 1 — Document, format, commands, single-slide editor

- `Model`, `Geometry`, `Commands`, `Format` with full tests: round trip folder → ZIP → folder with no loss (compare normalised YAML and resources), validation errors are reported with location, migration from a fake v0 to v1 is tested.
- Undo/redo with composite transactions; a failing step inside a composite leaves the document unchanged (test).
- `UI` editor: central canvas with zoom/fit, thumbnails, toolbar; text, image, shape, line, arrow, group, code block; select, multi-select, drag, resize, rotate, z-order, opacity, fill, border; copy/cut/paste/duplicate/delete; align/distribute; group/ungroup; snapping guides. Rich text inside a text box (§6). Shared styles and palette with local overrides.
- New/open/save (folder and ZIP), title, add/duplicate/delete/reorder slides, unsaved-changes prompt.
- Per-slide size with presets (landscape, square, portrait, tall-narrow, custom) and the aspect-change dialog (keep / scale proportionally / ask AI — the last option can be a disabled placeholder until phase 5).
- Run the Server host and **actually use the editor in a browser** before claiming it works; say which browser and what you tried.

### Phase 2 — Sections, reorder grid, descriptions and notes, semantics

- Section model and thumbnail grid with drag and drop, multi-select, move across sections, collapse/expand, rename, delete section keeping or deleting slides, double-click to edit (§11).
- Description and notes dialog with basic formatting, save/cancel, indicator on thumbnails (§10).
- Semantic metadata on objects, relations, queries by role/type/language/tag/slide/section (§7). Rules stored at slide/section/document level and applied through commands (§8) — the deterministic part only; AI-generated rules come in phase 5.

### Phase 3 — Presentation mode

Full screen when available, start from first or current slide, keyboard navigation, Esc, letterboxing with colour or background image, mixed aspects on one screen without distortion (§12).

### Phase 4 — Page view, layout engine, PDF

Page formats and orientation, margins, gaps, per-slide size on the page, alignment, borders, background; grid and flow; row/page breaks; per-section behaviour; overflow warnings; handles, numeric fields, sliders with live preview (§13–§15). PDF export using the same layout and the same geometry/text rules (§21). Test the layout engine headless with golden layouts (expected rectangles), not only visually.

### Phase 5 — AI chat

Agent Framework adapter, tools over `Commands`/`Rules`/`Layout`/export, context (current slide, selection, section, page, layout). Generate a slide from its description, describe an existing slide, propose missing metadata, turn a user prompt into a stored rule, "ask AI" option of the aspect-change dialog. Every AI change is one undoable composite. Stale-version check. Chat history separate from the document. Provider and credentials from configuration only; if none is configured, the chat says so clearly. Write tests with a fake model that returns scripted tool calls; real-provider tests are opt-in and skipped by default.

### Phase 6 — Scripting and animations

Scripting host on CodeSharp with PySharp and C# adapters; script context exposes affected objects, graphics API, commands and permitted services; persistent changes go through commands. Never run code on open. Define and document the execution isolation you actually provide (separate process with limits is the expected direction; *ask* before choosing). Declarative animations, playback, continuity transitions, PDF static state (§17, §18).

### Phase 7 — PPTX and speech

PPTX import/export with a loss report and proportional fitting to a common target size (§20). Azure Speech STT adapter with browser capture in Server and native capture in Hybrid, editable draft before sending (§19). Without an Azure account, test the pipeline with a fake recogniser and mark real recognition as *not tested*.

---

## 6. Decisions to ask the owner about (do not decide alone)

- Approval of the phase 0 proposal (always).
- Any dependency with a commercial, dual or revenue-threshold licence (PDF and PPTX rendering libraries are the usual case).
- Installing the MAUI workload or any other workload/tool.
- Isolation model for general-purpose script execution.
- Which AI provider/model to configure by default (keep the code provider-neutral regardless).
- Diverging from CodeSharp as the scripting contract.

For everything else, pick a sensible default, write it in `ARCHITECTURE.md` with the reason, and continue.

---

## 7. Definition of done for every increment

- `dotnet build` and `dotnet test` succeed from the repository root; report the counts (passed / failed / skipped) and the command used.
- No `bin`, `obj`, logs, packages or scratch files inside the repository (`git status` is clean after build and test).
- Docs updated: `README.md`, `USAGE.md` (installation first), `ARCHITECTURE.md`, `ROADMAP.md` (implemented / planned), `OPENPOINTS.md` (known limits, deviations from the spec, things not tested).
- The behaviour visible in the UI was exercised in a running host, or the report says explicitly that it was not.
- Local commit with an English message describing what changed and what is not done.

## 8. Report format (to the owner, in Italian)

1. What was done in this increment (by spec section).
2. Tests: command, counts, anything skipped and why.
3. What was **not** done or **not** tested, and why.
4. Deviations from `Prompt-completo.md` and open decisions.
5. Next step you propose.

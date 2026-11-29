# StoryPoint — Roadmap

Acceptance criteria: [docs/PROPOSAL.md](docs/PROPOSAL.md), section 10.3.

- [x] Phase 0 — proposal, approved 2026-11-28
- [x] Phase 1 — document, format, commands, single-slide editor
  - [x] Immutable model, YAML format, folder and ZIP, validation, migrations
  - [x] Commands, atomic batches, undo/redo, stale-change detection
  - [x] Text layout with bundled fonts, SVG rendering, code highlighting
  - [x] Editor: insert, select, move, resize, rotate, order, align, distribute, group, snapping, clipboard, rich
        text, code, images, shared styles, slides, slide size dialog, new/open/save
  - [x] One writer per document, detection of changes made on disk, recovery copies
- [x] Phase 2 — sections, descriptions and notes, semantics and rules
  - [x] Sections view: drag and drop, multiple selection, add, rename, collapse, move and delete sections, page
        break setting
  - [x] Description and notes dialog with basic formatting; indicator on slides
  - [x] Role, level, description, tags and relations of objects; search
  - [x] Structured rules with document, section and slide scope, applied as one undoable change
- [x] Phase 3 — presentation mode: first or current slide, keys, full screen, background color or picture
- [x] Phase 4 — page view, layout engine, PDF export
  - [x] A3, A4, A5 and custom pages, margins, gaps, grid and flow, breaks, section breaks, overflow warnings
  - [x] Resizing slides on the page, borders with shared styles, live preview
  - [x] PDF with the same layout, fonts and shaping; no descriptions or notes
- [x] Phase 5 — AI chat
  - [x] Agent Framework orchestration, provider-neutral tools, Azure AI Foundry
  - [x] One undo step per answer, stale-change check, stop, token count
  - [x] Slide from description, describe slide, meanings, rule placements, recompose after a size change, PDF offer
- [x] Phase 6 — animations and scripting
  - [x] Enter, click and command sequences; steps; position, size, rotation and opacity; easing
  - [x] Playback in the presentation, preview on the canvas, continuity transition between slides
  - [x] Static state in page view and PDF
  - [x] CodeSharp contract: C# (Roslyn) adapter and PySharp; worker process limited in time and memory; consent
  - [x] Run action of code blocks with output into a text box; animation and script tools in the chat
- [x] Phase 7 — PowerPoint import and export with a loss report
- [x] Phase 7 — speech input with Azure AI Speech: microphone, partial and final text, editable draft:
      **waiting for the owner's review**

- [x] Desktop Hybrid host (.NET MAUI, Windows): same editor and services, microphone, full screen, question on
      closing: **waiting for the owner's review**
- [x] Application icon; one title bar on the desktop, the editor's, with the window buttons in it
- [x] Pictures generated on request from descriptions the assistant proposes: **waiting for the owner's review**
- [x] Native file dialogs on the desktop (open, save, folder, exports); the browser shows where it saves
- [x] Installation for the current user with a Start menu entry (`ops/Install.cs`)
- [x] Progress of the assistant and of the pictures while they work
- [x] Pages composed by hand: slides of other documents copied onto sheets (A4, A3, free), moved, resized, bordered,
      laid out, hidden and updated from their originals: **waiting for the owner's review**
- [x] Slides added one at a time from a panel that stays open, by click or drag, with the documents used lately
- [x] StoryWords, a second application sharing the assistant and the look: see its
      [roadmap](docs/storywords/ROADMAP.md)
- [ ] Attachments in the StoryPoint chat
- [ ] Installer package for other computers (see [OPENPOINTS.md](OPENPOINTS.md))
- [x] Code editor (Monaco) for scripts and code blocks; flat interface with title bar, toolbar tabs and status bar,
      styled with Tailwind CSS: **waiting for the owner's review**

Not in scope: collaboration, comments, charts, embedded objects, macros, audio and video, printing, PDF import,
specialised narrative model.

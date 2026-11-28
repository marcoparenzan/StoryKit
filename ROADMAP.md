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
- [x] Phase 2 — sections, descriptions and notes, semantics and rules: **waiting for the owner's review**
  - [x] Sections view: drag and drop, multiple selection, add, rename, collapse, move and delete sections, page
        break setting
  - [x] Description and notes dialog with basic formatting; indicator on slides
  - [x] Role, level, description, tags and relations of objects; search
  - [x] Structured rules with document, section and slide scope, applied as one undoable change
- [ ] Phase 3 — presentation mode
- [ ] Phase 4 — page view, layout engine, PDF
- [ ] Phase 5 — AI chat (also: metadata suggestions, rules written from their instruction)
- [ ] Phase 6 — scripting (CodeSharp contract, C# scripting first) and animations
- [ ] Phase 7 — PPTX and speech input

Desktop Hybrid host: starts when the MAUI workload is approved (D5).

Not in scope: collaboration, comments, charts, embedded objects, macros, audio and video, printing, PDF import,
specialised narrative model.

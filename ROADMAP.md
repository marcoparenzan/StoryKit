# StoryPoint — Roadmap

Acceptance criteria: [docs/PROPOSAL.md](docs/PROPOSAL.md), section 10.3.

- [x] Phase 0 — proposal, approved 2026-11-28
- [ ] Phase 1 — document, format, commands, single-slide editor: **waiting for the owner's review**
  - [x] Immutable model, YAML format, folder and ZIP, validation, migrations
  - [x] Commands, atomic batches, undo/redo, stale-change detection
  - [x] Text layout with bundled fonts, SVG rendering, code highlighting
  - [x] Editor: insert, select, move, resize, rotate, order, align, distribute, group, snapping, clipboard, rich
        text, code, images, shared styles, slides, slide size dialog, new/open/save
  - [ ] Server robustness: recovery copy, one writer per document (see [OPENPOINTS.md](OPENPOINTS.md))
- [ ] Phase 2 — sections, reorder grid, descriptions and notes, semantics and rules
- [ ] Phase 3 — presentation mode
- [ ] Phase 4 — page view, layout engine, PDF
- [ ] Phase 5 — AI chat
- [ ] Phase 6 — scripting (CodeSharp contract, C# scripting first) and animations
- [ ] Phase 7 — PPTX and speech input

Desktop Hybrid host: starts when the MAUI workload is approved (D5).

Not in scope: collaboration, comments, charts, embedded objects, macros, audio and video, printing, PDF import,
specialised narrative model.

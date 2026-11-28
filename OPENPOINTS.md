# StoryPoint — Open points

## Known limits

### Saving and recovery

- The recovery copy is written about two seconds after a change. A crash inside that time loses the last changes.
- **Text still being typed** in a text box or in the notes dialog is not in the document yet, so it is not in the
  recovery copy either.
- The one-writer rule holds inside one server process. Other processes and programs are only noticed when saving.
- After a lost connection (as opposed to a closed window) the document stays reserved until Blazor gives up the
  circuit, about three minutes.
- Recovery copies stay until they are restored and saved, or deleted by the user.
- No upload or download of documents through the browser: they are opened and saved in the server workspace.

### Editing

- Fonts embedded in a document are preserved but not used for display; only the three DejaVu families are drawn.
  Other families are substituted (shown in the font list). Fonts installed on the host are ignored.
- Line breaking covers spaces, hyphens, explicit breaks and ideographs only; no right-to-left or vertical text;
  no fallback font for missing glyphs.
- While text is being edited the browser wraps it, so lines can differ slightly until editing ends.
- The clipboard does not exchange text or images with other applications.
- Resizing a group does not change text sizes, and is approximate for rotated children.
- The property bar shows the formatting of the first selected object and of its first run. On a narrow window it
  scrolls sideways.
- Shared styles can be added and changed, not renamed or deleted.
- Objects dragged outside the slide stay visible around it in the editor.

### Sections, notes, meaning and rules

- Collapsing a section is part of the document: it counts as a change and as an undo step.
- In the sections view slides can be reordered with the mouse only.
- A slide title is changed from the editor ("Slide…"), not from the sections view.
- Meaning is edited for one object at a time.
- The instruction of a rule is not interpreted when the rule is applied: only its structured placements are. The
  assistant can write the placements from the instruction.
- Rules do not move objects inside groups. A rule can place by role and set a style, nothing else.
- Search does not read code kept in resource files.
- Animations are preserved in the file but cannot be edited or played (phase 6).

### Presentation

- Animations and transitions are not played (phase 6).
- No presenter view, no second screen support, no closing screen after the last slide.
- A background picture fills the screen and may be cropped.

### Pages and PDF

- **The PDF shows the stored positions.** The chosen static state of animations is not applied yet (phase 6).
- Slides are reordered in the Sections view, not on the pages.
- The corner handle works in flow mode with one slide selected.
- In grid mode individual widths and alignment settings are ignored (slides are centred in their cells).
- The page bars scroll sideways when the window is narrower than about 1600 pixels.
- Images are written as decoded pixels, so a document with large JPEG pictures gives a larger file.
- SVG pictures cannot be exported (reported as a warning).
- A damaged picture with a valid header can be inserted; it is noticed only at export.
- The PDF has no tags, links or bookmarks. Ligatures may be copied from it as single characters.
- Export runs in the browser window's own thread of work: a very large document makes that window wait.

### Assistant

- It does not see pictures or how a slide looks: it works from the structure. Descriptions of image slides are weak.
- Pictures cannot be generated, although the configuration names an image model.
- Answers appear when complete (no streaming); a turn can take tens of seconds.
- Each request sends the instructions, the state and about 35 tool declarations: roughly 11,000 to 25,000 tokens in
  the tests. There is no budget, no rate limit of its own and the `RateLimits` settings of the file are ignored.
- The reasoning effort setting is not passed to the model.
- The conversation is lost when the window is reloaded or another document is opened.
- Text typed on the canvas and not yet stored while an answer is running is not protected by the stale check.
- The stale check covers what a turn writes, not what it only read.
- Tools do not exist yet for scripts, animations, presentation start and PowerPoint (phases 6 and 7).
- Replies are shown as plain text.

### General

- The user interface is in English only.
- Platform services are not abstracted: `UI` uses `Workspace` directly. Needed before the desktop host.
- Resource bytes are held in memory.

## Not tested

- The assistant with other models or providers, long conversations, service limits (429), very large documents.
- Its results vary from run to run; the real-model tests check a few properties of a few requests.
- Browsers other than Microsoft Edge (drag and drop included); touch and pen; input methods for East Asian
  languages; screen readers.
- The browser's "leave page" question is accepted automatically by the browser check, not examined.
- Editing text inside a group or a rotated object in the browser (moving inside groups is tested).
- Dark code theme and the wrap and shrink overflow modes by eye.
- Line wrapping of long paragraphs compared between the editing surface and the rendered slide.
- Documents with many slides or large images (performance, also of the recovery copy).
- Publishing the server, running outside the Development environment, Linux, macOS (SkiaSharp needs an extra
  native package on Linux).
- Full screen in a visible browser window and the real Esc key there (tested headless, Esc simulated by leaving
  full screen from the page).
- The PDF in Adobe Acrobat or other readers, and printed on paper (read with PdfPig, looked at through pdfium).
- Custom page sizes and the gap controls in the browser (the engine is tested).

## Waiting for the owner

- D2 Speech SDK licence (needed for phase 7), D4 script isolation (needed next, for phase 6), D5 MAUI workload. See [docs/PROPOSAL.md](docs/PROPOSAL.md), section 0.
- Whether PySharp is still wanted as a second scripting language besides C# (§17 requires it).

## Dependencies

- Runtime packages are MIT, except Google.Protobuf (BSD-3-Clause), brought by Agent Framework; PdfPig (Apache-2.0)
  is used by tests and the browser check only. The DejaVu fonts have their own permissive licence.
- The test platform brought in by xunit.v3 includes Microsoft telemetry; the environment variable
  `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` disables it.
- Notices for the grammars inside `TextMateSharp.Grammars` and for the native libraries inside SkiaSharp and
  HarfBuzzSharp are not collected yet.

## Found in other projects (not modified)

- SkiaSharp 4.158.0: drawing a deferred (encoded) image on a PDF canvas ends the process with an access violation.
  Avoided here by decoding first. Not reported to its authors.
- CodeSharp has no C# implementation.
- `PySharp.CodeSharp` cannot cancel a running script and has no separate error stream.
- PySharp scripts can load .NET assemblies through `clr`: isolation must be at process or OS level.

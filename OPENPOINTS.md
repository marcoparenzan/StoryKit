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
- Shared styles can be added and changed, not renamed or deleted. Slide border styles cannot be edited yet.
- Objects dragged outside the slide stay visible around it in the editor.

### Sections, notes, meaning and rules

- Collapsing a section is part of the document: it counts as a change and as an undo step.
- In the sections view slides can be reordered with the mouse only.
- A slide title is changed from the editor ("Slide…"), not from the sections view.
- The page break of a section and the slide border are stored, but visible only from phase 4 (page view).
- Meaning is edited for one object at a time.
- The instruction of a rule is **not interpreted**; only its structured placements are applied (phase 5).
- Rules do not move objects inside groups. A rule can place by role and set a style, nothing else.
- Search does not read code kept in resource files.
- Animations are preserved in the file but cannot be edited or played (phase 6).

### General

- The user interface is in English only.
- Platform services are not abstracted: `UI` uses `Workspace` directly. Needed before the desktop host.
- Resource bytes are held in memory.

## Not tested

- Browsers other than Microsoft Edge (drag and drop included); touch and pen; input methods for East Asian
  languages; screen readers.
- The browser's "leave page" question is accepted automatically by the browser check, not examined.
- Editing text inside a group or a rotated object in the browser (moving inside groups is tested).
- Dark code theme and the wrap and shrink overflow modes by eye.
- Line wrapping of long paragraphs compared between the editing surface and the rendered slide.
- Documents with many slides or large images (performance, also of the recovery copy).
- Publishing the server, running outside the Development environment, Linux, macOS.

## Waiting for the owner

- D2 Speech SDK licence, D3 PDF library (recommended: SkiaSharp), D4 script isolation, D5 MAUI workload,
  D6 AI provider. See [docs/PROPOSAL.md](docs/PROPOSAL.md), section 0.
- Whether PySharp is still wanted as a second scripting language besides C# (§17 requires it).

## Dependencies

- Runtime packages are MIT. The DejaVu fonts have their own permissive licence.
- The test platform brought in by xunit.v3 includes Microsoft telemetry; the environment variable
  `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` disables it.
- Notices for the grammars inside `TextMateSharp.Grammars` are not collected yet.

## Found in other projects (not modified)

- CodeSharp has no C# implementation.
- `PySharp.CodeSharp` cannot cancel a running script and has no separate error stream.
- PySharp scripts can load .NET assemblies through `clr`: isolation must be at process or OS level.

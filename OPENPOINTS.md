# StoryPoint — Open points

## Known limits of phase 1

- **Two browser tabs can open the same document; the last save wins.** No lock yet.
- **No automatic or recovery copy.** A lost connection or a server restart loses unsaved changes.
- No upload or download of documents through the browser: they are opened and saved in the server workspace.
- Fonts embedded in a document are preserved but not used for display; only the three DejaVu families are drawn.
  Other families are substituted (shown in the font list). Fonts installed on the host are ignored.
- Line breaking covers spaces, hyphens, explicit breaks and ideographs only; no right-to-left or vertical text;
  no fallback font for missing glyphs.
- While text is being edited the browser wraps it, so lines can differ slightly until editing ends.
- The clipboard does not exchange text or images with other applications.
- No editing of semantics, rules, descriptions, notes or sections (phase 2) or animations (phase 6). They are
  preserved in the file.
- Resizing a group does not change text sizes, and is approximate for rotated children.
- The property bar shows the formatting of the first selected object and of its first run. On a narrow window it
  scrolls sideways.
- Shared styles can be added and changed, not renamed or deleted. Slide border styles cannot be edited yet.
- The slide border is stored and edited, but visible only from phase 4 (page view).
- The user interface is in English only.
- Platform services are not abstracted: `UI` uses `Workspace` directly. Needed before the desktop host.
- Resource bytes are held in memory.
- Objects dragged outside the slide stay visible around it in the editor.

## Not tested

- Browsers other than Microsoft Edge; touch and pen; input methods for East Asian languages; screen readers.
- The browser's "leave page" warning with unsaved changes.
- Editing text inside a group or a rotated object in the browser (moving inside groups is tested).
- Dark code theme and the wrap and shrink overflow modes by eye.
- Line wrapping of long paragraphs compared between the editing surface and the rendered slide.
- Documents with many slides or large images (performance).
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

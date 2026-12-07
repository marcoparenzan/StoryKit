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

### Presentation

- Code cannot be run while presenting; the output box shows what the last run stored.
- No presenter view, no second screen support, no closing screen after the last slide.
- A background picture fills the screen and may be cropped.

### Animations

- Only x, y, width, height, rotation and opacity; no color, path or text animations. No video export.
- The dialog edits the first and last value of an animation; values in between are kept but cannot be edited.
- One kind of transition, "continuity", between objects placed directly on the slide. Moving back plays none.
- Leaving objects fade only when both slides fit the screen at the same scale; text does not scale while an object
  changes size.
- Frames are drawn on the server, about 30 a second, each one rendering the whole slide: not smooth on a slow
  connection and not measured on large slides.
- Removing an object removes its animations; undo restores both.

### Scripts

- **No sandbox:** a script has the user's rights over files and network, including configuration files with keys.
- Windows only. The time (30 s) and memory (768 MB) limits are not configurable in the settings file.
- No interactive input; output is shown at the end and cut after 64 KB.
- Scripts cannot add pictures or other files, and cannot start other processes.
- No editor help (completion, error marks) and no check before running.
- Each C# run compiles from scratch and takes a few seconds.
- Rules that name a script do not run it.
- A run blocks the window: the document cannot be edited meanwhile.

### Pages and PDF
- Slides are reordered in the Sections view, not on the pages.
- The corner handle works in flow mode with one slide selected.
- In grid mode individual widths and alignment settings are ignored (slides are centred in their cells).
- The page bars scroll sideways when the window is narrower than about 1600 pixels.
- Images are written as decoded pixels, so a document with large JPEG pictures gives a larger file.
- SVG pictures cannot be exported (reported as a warning).
- A damaged picture with a valid header can be inserted; it is noticed only at export.
- The PDF has no tags, links or bookmarks. Ligatures may be copied from it as single characters.
- Export runs in the browser window's own thread of work: a very large document makes that window wait.

### Copied slides

- A copy is not live: it changes only with **Update from original**, which reads the original as last saved. Nothing
  says that an original has changed.
- A copy cannot be edited or opened inside, nor turned into ordinary objects; its animations do not play.
- Originals are found by name or path: after moving or renaming one, each copy needs **Choose original…**.
- The full path of an original outside the documents folder is stored in the file.
- Slides are distributed over the sheets by hand: nothing fills several sheets by itself.
- While a slide is dragged from the panel no outline shows where it will land or how large it will be.
- Every copy holds its slide, so a document with many copies of large slides grows, and slides copied twice are
  stored twice (pictures once).
- The assistant sees copies but has no tool to import, update, lay out or hide them.
- A program version older than this feature cannot read documents with copies or hidden objects (the format version
  did not change).
- PowerPoint export does not cut what reaches beyond the edges of a copied slide.

### PowerPoint

- Export: one slide size for all; no layouts or placeholders (so PowerPoint's outline view and accessibility tools
  do not see titles); shared styles become local formatting; fonts are not embedded, and the DejaVu fonts are
  missing on most computers, so text may wrap differently; WebP and SVG pictures are left out; highlighted code
  lines need PowerPoint 2019 or later; shrink-to-fit code keeps its size.
- Import, reported: animations, transitions, comments, charts, SmartArt, embedded objects, ink, audio and video,
  macros, links, linked pictures, EMF, WMF and TIFF pictures, cropping, mirroring, gradients and patterns (one
  color), shadows and 3-D, shapes other than rectangle, rounded rectangle, ellipse, triangle and diamond, table
  styles, vertical text, columns, strikethrough, superscript, numbering styles.
- Import, reported too: highlighting of text.
- Import, **not reported**: bullet characters and their color, character spacing, tab stops, text outline and glow,
  line joins and compound lines, theme effects applied through shape styles, sizes of line ends.
- Conversion runs in the window's own thread of work: a large file makes that window wait, with no progress or stop.

### Speech

- One language, from the settings; it cannot be chosen in the window and is not detected.
- Dictation into the chat only: no voice commands, no dictation into text boxes, no speech synthesis.
- A listening round stops after five minutes of audio. No volume meter.
- Not in the configuration: a budget or limit on use of the service.

### Look and code editor

- No dark theme. The code editor has colours and its own editing help, but no completion or error marks for the
  script model, and no search of the document's YAML: the YAML of the document is not shown in the application.
- The editor is loaded with the page (several megabytes of scripts) also when no code is opened.
- The toolbars have no keyboard shortcuts to switch tab and are not arranged as full ARIA toolbars.
- The first build downloads the Tailwind program; an offline machine needs it copied into
  the build output folder. Linux and macOS entries exist but were never tried.

### Desktop application

- Windows only, not signed; it needs the .NET 11 and WebView2 runtimes.
- There is no installer and no automatic update: the application is published to a folder.
- The title band of MAUI is removed by relying on the names of two of its elements; check after updating MAUI.
- While presenting in a window (not full screen), the window cannot be moved.
- Moving the window by dragging, snap layouts, screens with scaling other than 100% and several screens were not
  tried by hand: the desktop check asks the window what it would do at some points.
- **Save as…** writes only `.storypoint` files; a folder document needs **Save as folder…**. To open a folder
  document one chooses its `story.yaml`.
- The application cannot be started with a document (no file association, no command line argument), and keeps no
  list of recent files.
- Closing asks about unsaved changes, but text still being typed in a box is not kept.
- The same document open in the server and in the desktop application is only noticed when saving.
- No clipboard exchange with other programs, no use of installed fonts.

### Assistant

- It does not see pictures or how a slide looks: it works from the structure. Descriptions of image slides are weak.
- Pictures: consistency between them relies on the written style only (no reference images); quality and size are
  not chosen in the window; the cost is not shown; at most 40 proposals at a time; the proposals are lost with the
  conversation. Pictures are about 2 MB each, and a document with many of them makes every recovery copy large.
- A turn can take tens of seconds, much of it with only "Thinking" and the time: the model's reasoning is not
  shown, and the service may deliver what it writes in bursts (in the real test the count of characters of a tool
  request appeared only once).
- A picture shows no partial image while it is drawn (the service offers it; not used). The canvas does not move to
  the slide being drawn.
- Each request sends the instructions, the state and about 35 tool declarations: roughly 11,000 to 25,000 tokens in
  the tests. There is no budget, no rate limit of its own and the `RateLimits` settings of the file are ignored.
- The reasoning effort setting is not passed to the model.
- The conversation is lost when the window is reloaded or another document is opened.
- Text typed on the canvas and not yet stored while an answer is running is not protected by the stale check.
- The stale check covers what a turn writes, not what it only read.
- It cannot start a presentation. The tools for animations, scripts and the PowerPoint offer were tested with a
  simulated model only.
- Replies are shown as plain text.

### General

- The user interface is in English only.
- Platform services are only partly abstracted: `UI` uses `Workspace` directly; only the file dialogs and the title
  bar are behind interfaces.
- Resource bytes are held in memory.

## Not tested

- Copied slides and the new dialogs **in the desktop application**: the desktop check was run once after this change
  while the computer was in use, a typed key reached a Windows dialog, and everything from "Save as" on failed. The
  checks before it passed (title bar, editor, opening the sample, code run, code editor, presentation).
- Copied slides by hand in a real window, with large real documents, and a source with fonts that are missing.
- Dragging a slide from the panel in the desktop application (tested in the browser only), and how quickly the panel
  responds with a large source document.
- The assistant with other models or providers, long conversations, service limits (429), very large documents.
- Its results vary from run to run; the real-model tests check a few properties of a few requests.
- Browsers other than Microsoft Edge (drag and drop included); touch and pen; input methods for East Asian
  languages; screen readers.
- The browser's "leave page" question is accepted automatically by the browser check, not examined.
- Animations with continuity between slides of different shapes by eye; command animations and run actions chosen
  through the dialog in the browser (covered by controller tests only).
- Scripts started from the assistant's button in the browser.
- The interface in browsers other than Edge, at widths below 900 pixels, with high contrast or zoomed text.
- The desktop application on Windows 10, with several windows or screens, with a real microphone, or by hand: it was
  driven by the desktop check on Windows 11, which types paths into the file dialogs. Replacing a file or a folder
  document through them, and choosing a PowerPoint file to import in the Windows picker.
- A series of several pictures with the real service (one picture at a time was generated with it, in a test and in
  the browser; series with a simulated generator).
- The progress of the assistant and of pictures in the desktop application with the real services.
- Speech with a real microphone and a real voice, noise, long dictation, other languages than Italian, other
  browsers (they must resample the microphone to 16 kHz). Recognition was tried with a synthetic Italian voice.
- PowerPoint files from other programs (LibreOffice, Google Slides, Keynote), from older versions, in the strict
  Open XML form, large real presentations. Import was tried on files made by the tests and by PowerPoint 16.
- Exported files in PowerPoint on Mac, PowerPoint for the web, LibreOffice or Google Slides.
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

- Whether a stronger script sandbox (AppContainer) is wanted.
- Whether the Windows App SDK licence (see Dependencies) is acceptable for distribution.

## Dependencies

- Runtime packages are MIT, except Google.Protobuf (BSD-3-Clause), brought by Agent Framework, and the **Azure
  Speech SDK** (Microsoft proprietary terms, approved as D2); PdfPig (Apache-2.0) is used by tests and the browser
  check only. The DejaVu fonts have their own permissive licence.
- Before distributing the application, the Speech SDK terms ask: only the files of its REDIST list, terms for end
  users at least as protective as Microsoft's, indemnification of Microsoft; the SDK may collect usage data.
- The Speech SDK has native libraries and needs the Visual C++ runtime on Windows.
- The desktop build reports warnings PRI249 from the Windows resource indexer about file names of the code editor;
  the editor was checked to work.
- Build tool: Tailwind CSS (MIT), not part of the application; its output is.
- The desktop application brings, through .NET MAUI: the **Windows App SDK** and **Win2D** under Microsoft's
  proprietary terms (distributable with applications for Windows, with conditions), and WebView2 under a BSD-style
  licence.
- The test platform brought in by xunit.v3 includes Microsoft telemetry; the environment variable
  `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` disables it.
- Notices for the grammars inside `TextMateSharp.Grammars` and for the native libraries inside SkiaSharp and
  HarfBuzzSharp are not collected yet.

## Found in other projects (not modified)

- SkiaSharp 4.158.0: drawing a deferred (encoded) image on a PDF canvas ends the process with an access violation.
  Avoided here by decoding first. Not reported to its authors.
- CodeSharp has no C# implementation; the adapter is in `StoryKit.Scripting.CSharp` and could move to the suite.
- `PySharp.CodeSharp` cannot cancel a running script and has no separate error stream.
- PySharp scripts can load .NET assemblies through `clr`: isolation must be at process or OS level.

- From a story: the scene lines are recognised by their names, in Italian or English.
- The box of a long text is sized by an estimate of its lines: check the slides with much text.
- Title and closing slides have no picture.
- A picture of a scene can show a character twice, or an extra that looks like one: draw it again saying so.
- Earlier pictures of a scene are not kept, only what Undo can bring back.
- Bringing a story again does not follow a new order of its scenes: slides already there stay where they are.

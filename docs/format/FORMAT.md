# StoryPoint document format, version 1

A complete example: [sample/story.yaml](sample/story.yaml). The code that defines the format is
`StoryReader` / `StoryWriter` in `src/StoryPoint.Format`, and the invariants are in
`src/StoryPoint.Model/StoryValidator.cs`.

## Package

```text
my-story/                       my-story.storypoint  (ZIP with the same entries)
├─ story.yaml                   the document: UTF-8, LF
└─ resources/
   ├─ images/  fonts/  media/  code/
```

- A folder and a ZIP archive are the same document.
- Paths are relative, use `/`, and may not contain `.` or `..` segments, `\`, `:` or reserved device names.
- Files that no resource lists are preserved.
- Each resource records a SHA-256. A file changed outside the application is accepted with a warning and the hash is
  updated at the next save. A missing file is an error.
- Saving a ZIP writes a temporary file and replaces the target. Saving a folder writes the other files first and
  replaces `story.yaml` last. Files that are no longer listed stay in the folder.
- Limits when reading: 512 MB expanded, 5000 files, 20 million characters of YAML. Links inside a folder are not followed.

## YAML rules

- One document; **no anchors, aliases or tags**; nesting up to 64 levels.
- Unknown properties are errors, reported with line and column.
- Properties equal to their default may be omitted. Quote strings that could be read as something else; the writer
  does it automatically.

## Top level

| Key | Contents |
|---|---|
| `format`, `formatVersion` | `storypoint`, `1`. Newer versions are refused; older ones are migrated. |
| `id` | Id of the document |
| `metadata` | `title`, `defaultSlideSize: [width, height]` |
| `resources` | `id`, `kind` (image, font, media, code), `path`, `mediaType`, `sha256` |
| `styles` | `colors` (id, value), `text` (id + text properties), `shapes` and `slideBorders` (id + paint) |
| `rules` | `id`, `scope` (document, section, slide), `target`, `enabled`, `prompt`, `script`, `whenSlideHasRole`, `apply` |
| `scripts` | `id`, `language`, `source` **or** `resource` |
| `presentation` | `background`, `backgroundImage` |
| `layout` | `page` (format, size, margins `[top, right, bottom, left]`, gap `[x, y]`, background), `mode` (flow, grid), `rows`, `columns`, `defaultSlideWidth`, `alignX`, `alignY`, `placements` (slide, width, breakBefore) |
| `sections` | `id`, `name`, `collapsed`, `breakBefore` (none, row, page), `slides` |

- **Ids** start with a letter or `_` and contain letters, digits, `_ - .`. They are unique in the document and every
  reference must point to an element of the right kind.
- **Colors** are `#RRGGBB`, `#RRGGBBAA` or `palette:<colorId>`.
- **Text properties:** `font`, `size`, `bold`, `italic`, `underline`, `color`.
- **Paint:** `fill`, `stroke`, `strokeWidth`, `dash` (solid, dashed, dotted), `cornerRadius`.
- **Units:** slide units inside a slide, points on a page.

## Slide

`id`, `title`, `size: [width, height]`, `staticState` (`initial`, `final`, `step:N@Tms`), `description`, `notes`
(both `paragraphs`), `background` (color, image), `border` (style + paint), `objects` (back to front),
`transition` (kind, durationMs, easing), `timeline`.

A **timeline** is a list of sequences (`id`, `trigger`: enter, advance, command). Steps run in order; the animations
of a step run together: `target`, `property` (x, y, width, height, rotation, opacity), `durationMs`, `delayMs`,
`easing`, `keys: [[position 0..1, value], …]` with at least two increasing positions.

## Objects

Common: `type`, `id`, `name`, `frame: [x, y, width, height]`, `rotation` (degrees clockwise), `opacity` (0..1),
`continuity`, `style`, `hidden` (kept, but not shown or exported), `semantics` (`role`, `level`, `description`,
`tags`, `relations: [{type, target}]`).

| `type` | Own properties | `style` refers to |
|---|---|---|
| `text` | `paragraphs`, `verticalAlign`, `format` (text properties), `paint` | text style |
| `image` | `resource`, `paint` | shape style |
| `shape` | `geometry` (rect, roundRect, ellipse, triangle, diamond; others are kept and drawn as rect), `paint` | shape style |
| `line` | `flipX`, `flipY`, `startCap`, `endCap` (none, arrow, dot), `paint` | shape style |
| `group` | `children`, positioned relative to the group origin; not empty | — |
| `code` | `language`, `source` **or** `resource`, `theme` (light, dark), `lineNumbers`, `highlight` (`"2,5-7"`), `overflow` (clip, wrap, shrink), `format`, `run` (script, output) | text style |
| `slide` | `content` (a slide, copied), `source` (`document`: a name in the documents folder or a full path; `slide`: its id there), `paint` (the border) | shape style |

The **content** of a `slide` object is a slide that depends on nothing around it: no shared styles and no palette
colors; its ids are its own; the resources it uses are listed by the document. The program writes it without
animations, transition and notes. `hidden` and the `slide` type were added within version 1: earlier builds report
them as unknown.

A **paragraph** has `align`, `list` (none, bullet, number), `level` (0..8), `lineSpacing`, `spaceBefore`,
`spaceAfter` and `runs`; a run is `text` plus text properties. A line feed inside a run is a line break.

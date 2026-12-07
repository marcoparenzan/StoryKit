# StoryImages project format, version 2

A project is a document, like a StoryPoint one: a folder with one YAML file that describes everything, and the files
beside it.

```text
XmasStory2026/
├─ project.yaml                      style, sizes and every item, UTF-8
├─ chat/<item>.yaml                  the conversation of each item
└─ resources/
   ├─ style/                         pictures that show the style
   └─ <item>/
      ├─ references/                 reference pictures (copies)
      ├─ poses/<item>-<pose>.png     approved pictures; -2, -3 … when a pose has several
      ├─ attachments/                files attached in the chat
      ├─ sheets/<item>-NN.png        sprite sheets, and <item>.yaml with what is in each cell
      ├─ index/                      index sheets
      └─ .storyimages/               candidates/, rejected/, replaced/
```

## `project.yaml`

| Key | Contents |
|---|---|
| `format`, `formatVersion` | `storykit-project`, `2` |
| `name` | Name of the project |
| `style` | `description` (replaces the style of each item), `rules` (added to those of each item), `images` (files in `resources/style/`, sent with every picture) |
| `size` | `[width, height]` of the pictures of new items; default 1024 × 1024 |
| `spritesheet` | `size` (default 4096 × 4096) and `cell` (default 512 × 512) |
| `items` | One entry per character, background or thing (below) |

| Key of an item | Contents |
|---|---|
| `id` | Names its folder and files: lower case words joined by hyphens |
| `name`, `description`, `rules`, `style` | The subject; `style` is used only when the project has none |
| `tags` | The kind and anything else: `personaggio`, `sfondo`, `oggetto`, `altro`, … |
| `size` | `[width, height]` of its new pictures, 64 to 4096 |
| `poses` | Names of the wanted poses |
| `references` | `id`, `file`, `role` (identity, body, clothes, style, pose), `used` |
| `pictures` | `id`, `pose`, `file`, `state` (candidate, approved, rejected, replaced), `size`, `created`, `model`, `prompt` |

`chat/<item>.yaml` holds `chat`: `id`, `from` (you, assistant), `at`, `about` (the pose discussed), `text`, `files`,
`requests` (`id`, `pose`, `description`, `size`, `done`), `similar` (`name`, `description`).

Files of an item are relative paths inside `resources/<item>/`. A pose may have several approved pictures. Unknown
properties are refused; the YAML rules are those of [StoryPoint](../format/FORMAT.md#yaml-rules).

## Items inside items, and the list from StoryWords

An item may have `parent`, the id of the item that holds it. Versions before 0.1.0-net11-preview.7 refuse a project that
has it.

The list copied in StoryWords is YAML: `format: storykit-sprites` and `items`, each with `name`, `kind` (personaggio,
sfondo, oggetto), `inside` (the name of the holder, optional) and `description` (optional).

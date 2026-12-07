# StoryImages project format, version 3

A project is a folder with one YAML file, which holds everything about it, and folders with only the pictures (and the
other files attached in a chat).

```text
XmasStory2026/
├─ project.yaml                      style, sizes, every item and its conversation, UTF-8
├─ .storyimages/                     history/ (copies of project.yaml), replaced/
└─ resources/
   ├─ style/                         pictures that show the style
   └─ <item>/
      ├─ references/                 reference pictures (copies)
      ├─ poses/<item>-<pose>.png     approved pictures; -2, -3 … when a pose has several
      ├─ attachments/                files attached in the chat
      ├─ sheets/<item>-NN.png        sprite sheets
      └─ .storyimages/               candidates/, rejected/, replaced/
```

Version 2 kept each conversation in `chat/<item>.yaml`. Such a project is converted when it is opened: the conversations
go into `project.yaml`, and the files and a copy of the old `project.yaml` are kept under `.storyimages/`. Programs
before 0.1.0-net11-preview.11 do not read version 3.

## `project.yaml`

| Key | Contents |
|---|---|
| `format`, `formatVersion` | `storykit-project`, `3` |
| `name` | Name of the project |
| `style` | `description` (replaces the style of each item), `rules` (added to those of each item), `images` (files in `resources/style/`, sent with every picture), `pixelGrid` (optional, 16–1024: new pictures are redrawn with that many large pixels on the longer side) |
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
| `parent` | The id of the item that holds it; absent at the top |
| `sheets` | The sprite sheets last made: `size`, `cell`, and `sprites` with `pose`, `sheet`, `at` `[x, y]`, `source` |
| `chat` | Messages: `id`, `from` (you, assistant), `at`, `about` (the pose discussed), `text`, `files`, `requests`, `similar` |

The order of the items is the order in the tree. A request is `id`, `pose`, `description`, `size`, `done`; a similar
item proposed is `name`, `description`.

Files of an item are relative paths inside `resources/<item>/`. A pose may have several approved pictures. Unknown
properties are refused; the YAML rules are those of [StoryPoint](../format/FORMAT.md#yaml-rules).

## The list from StoryWords

The list copied in StoryWords is YAML: `format: storykit-sprites` and `items`, each with `name`, `kind` (personaggio,
sfondo, oggetto), `inside` (the name of the holder, optional) and `description` (optional).

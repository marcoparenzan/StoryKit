# StoryImages folder format, version 1

```text
library/                         the folder of the sets
└─ marco/                        one image set
   ├─ set.yaml                   everything below, UTF-8
   ├─ references/                reference pictures (copies)
   ├─ poses/marco-<pose>.png     approved pictures
   ├─ attachments/               files attached in the chat
   ├─ index/                     index sheets
   └─ .storyimages/              candidates/, rejected/, replaced/
```

| Key of `set.yaml` | Contents |
|---|---|
| `format`, `formatVersion` | `storyimages`, `1` |
| `name`, `description`, `style`, `rules` | The subject and how it is drawn |
| `tags` | Optional. Lower case words to find the set: `character`, `background`, `object` or any other |
| `size` | `[width, height]` of new pictures, 64 to 4096 |
| `poses` | Names of the wanted poses: lower case words joined by hyphens |
| `references` | `id`, `file`, `role` (identity, body, clothes, style, pose), `used` |
| `pictures` | `id`, `pose`, `file`, `state` (candidate, approved, rejected, replaced), `size`, `created`, `model`, `prompt` |
| `chat` | `id`, `from` (you, assistant), `at`, `text`, `files`, `requests` (`id`, `pose`, `description`, `size`, `done`), `similar` (`name`, `description`) |

Every `file` is a relative path inside the set. A pose has at most one approved picture. Unknown properties are
refused; the YAML rules are those of [StoryPoint](../format/FORMAT.md#yaml-rules).

## The project of a story: `project.yaml`

In the folder of a story, outside the library, because sets are used again in other stories.

| Key | Contents |
|---|---|
| `format`, `formatVersion` | `storykit-project`, `1` |
| `name` | Name of the story |
| `style` | Drawing technique; when written, used instead of the style of each set |
| `rules` | Added to the rules of each set |
| `sets` | Folder names of the sets the story uses |

Only StoryImages reads it today.

# StoryWords project format, version 2

```text
XmasStory2026/
├─ words.yaml          every object, UTF-8
├─ chat/<id>.yaml      the conversation of each object
├─ files/              attached files
└─ .storywords/history copies taken before the chat changes the tree
```

| Key of `words.yaml` | Contents |
|---|---|
| `format`, `formatVersion` | `storywords`, `2` |
| `name` | Name of the project |
| `pictures` | Optional: name of the StoryImages project where the characters and scenes are drawn |
| `objects` | `id`, `parent` (absent at the top), `kind` (folder, story, scene, character, setting, object), `title`, `text` |

The order of the list is the order among brothers. Every parent must exist and there is no loop.
A chat file holds `chat`: `id`, `from` (you, assistant), `at`, `text`, `files`, `changes`. Unknown properties are
refused; the YAML rules are those of [StoryPoint](../format/FORMAT.md#yaml-rules). Version 1 projects are not read.

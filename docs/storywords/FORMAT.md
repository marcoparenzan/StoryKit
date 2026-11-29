# StoryWords document format, version 1

The code that defines it is `IdeaFormat` and the invariants are in `IdeaValidator` (`src/StoryWords.Core`).

```text
my-idea/                        my-idea.storywords  (ZIP with the same entries)
├─ words.yaml                   the structure: UTF-8, LF
├─ themes/<theme id>.md         summary and conversation of a theme
└─ attachments/                 files, named by a part of their hash
```

The package rules of StoryPoint apply ([format](../format/FORMAT.md#package)): safe relative paths, limits when
reading, atomic writes, no links, no YAML anchors or tags, unknown properties refused. Files that nothing refers to
are kept.

## `words.yaml`

| Key | Contents |
|---|---|
| `format`, `formatVersion` | `storywords`, `1` |
| `id`, `title` | The idea |
| `classes` | `id`, `name`, `color` (`#RRGGBB`) |
| `files` | `id`, `name`, `path` (under `attachments/`), `sha256`, `size` |
| `themes` | `id`, `parent`, `title`, `class`, `tags`, `links: [{theme, full}]`, `from` (message id), `collapsed`, `summarizedMessages` |

Themes with the same parent are in the order of the list. Ids are unique in the idea, ignoring letter case.

## A theme file

Blocks, each starting with a marker line, then a heading for reading, an empty line, the text and an empty line:

```markdown
<!-- storywords:summary -->
## Summary

Two rooms, perhaps three.

<!-- storywords:message id=m-1 from=you at=2026-11-29T15:00:00.0000000+00:00 files=f-1 -->
## You

How many rooms do we need?

<!-- storywords:message id=m-2 from=assistant at=2026-11-29T15:00:09.0000000+00:00 context=t-1/t-2| model=a-model tokens=120 -->
## Assistant

Start with two.
```

| Value | Meaning |
|---|---|
| `id`, `from` (`you`, `assistant`), `at` | Required |
| `files` | Ids of the files sent with the message, separated by commas |
| `context` | The theme path and links when the answer was given |
| `model`, `tokens` | Of an answer; the model name is percent-encoded |

A line of text that looks like a marker is written with a backslash before it. Editing the words by hand is possible;
text before the first marker is refused.

# StoryWords — Architecture

| Project | Contents |
|---|---|
| `StoryWords.Core` | `WordsProject` (the tree and its YAML), `WordsSession` (the folder), `WordsAssistant` (the chat's tools) |
| `StoryKit.Packages` | `SpriteList`, the text that passes to StoryImages; no model is used to write it |
| `StoryWords.UI` | `WordsController` (state and actions, testable without a browser) and the panes (tree, object, its chat, the assistant at the side) |
| `StoryWords.Server` | The local web host |

The tree is changed only through `WordsProject` (`Add` and `Move` before a brother, `Copy`, `ReplaceWords`, `Change`,
`Remove`; `Branch` and `PathOf` to walk it). The tools of the chats (`read_object`, `read_branch`, `find_objects`,
`create_object`, `write_object`, `edit_text`, `replace_everywhere`, `rename_object`, `set_kind`, `move_object`,
`copy_object`, `remove_object`, and `open_object` for the assistant at the side) work on a copy of the tree and record
steps. `read_chat` gives it the conversation of any object (the
newest 40,000 characters), so that no conversation is shut inside one object. The steps are applied, saved and made undoable only when
the answer ends well; a stopped or failed answer changes nothing.

## Scenes

The text of a scene is read by its line names (`SceneText`, in `StoryWords.Core`), also by StoryPoint. Telling asks
the assistant for the words after `Racconto:`.

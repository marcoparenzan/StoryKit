# StoryWords — Architecture

| Project | Contents |
|---|---|
| `StoryWords.Core` | `WordsProject` (the tree and its YAML), `WordsSession` (the folder), `WordsAssistant` (the chat's tools) |
| `StoryKit.Packages` | `SpriteList`, the text that passes to StoryImages; no model is used to write it |
| `StoryWords.UI` | `WordsController` (state and actions, testable without a browser) and the three panes |
| `StoryWords.Server` | The local web host |

The tools of the chat (`read_object`, `create_object`, `write_object`, `rename_object`, `move_object`,
`remove_object`) work on a copy of the tree and record steps. `read_chat` gives it the conversation of any object (the
newest 40,000 characters), so that no conversation is shut inside one object. The steps are applied, saved and made undoable only when
the answer ends well; a stopped or failed answer changes nothing.

## Scenes

The text of a scene is read by its line names (`SceneText`, in `StoryWords.Core`), also by the other applications.
Telling asks the assistant for the words after `Racconto:`. Drawing uses `StoryImages.Core`: `StoryScenes` makes an
item for each scene in the project of pictures, with the pictures of its cast, and `ScenePainter` makes the
illustration. The story file records the project of pictures it uses (`pictures:`).


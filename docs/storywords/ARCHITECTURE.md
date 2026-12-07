# StoryWords — Architecture

| Project | Contents |
|---|---|
| `StoryWords.Core` | `WordsProject` (the tree and its YAML), `WordsSession` (the folder), `WordsAssistant` (the chat's tools) |
| `StoryWords.UI` | `WordsController` (state and actions, testable without a browser) and the three panes |
| `StoryWords.Server` | The local web host |

The tools of the chat (`read_object`, `create_object`, `write_object`, `rename_object`, `move_object`,
`remove_object`) work on a copy of the tree and record steps. The steps are applied, saved and made undoable only when
the answer ends well; a stopped or failed answer changes nothing.

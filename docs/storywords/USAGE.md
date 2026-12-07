# StoryWords — Usage

## Installation

It needs the .NET 11 SDK (see [USAGE.md](../../USAGE.md#installation)). From the repository root:

```text
dotnet run --project src/StoryWords.Server
```

Then open <http://localhost:5220>. To install the command `storywords`, see
[installing the commands](../../USAGE.md#install-as-commands). There is no desktop application yet.

### Settings

| Setting (environment form) | Meaning | Default |
|---|---|---|
| `StoryWords:Folder` (`StoryWords__Folder`) | Folder of the projects; set only here, not in the window | `%USERPROFILE%\StoryWords` |
| `StoryWords:Project` (`StoryWords__Project`) | Project to open at start: its name or full path | — |
| `StoryKit:AiConfigFile`, `RALFAI_CONFIG_PATH`, `AzureAIFoundry:ModelId` | The model of the chat, as in [StoryImages](../storyimages/USAGE.md#settings) | — |

**The chat costs money** and sends the tree, the open object and what you write to the model service.

## Using it

| To | Do |
|---|---|
| Start | On the first page choose a project, or write a name, **New project** |
| See and change an object | Click it: title, kind and text above; the text is saved when you leave the field |
| Describe it by talking | Write in the chat below, Enter |
| Work on the whole project | **✦ Assistant**, the panel at the side (see below) |
| Let the chat build the tree | Ask, for example, “split the story into scenes” or “create the characters of this scene” |
| Add by hand | **＋ Inside** or **＋ Beside**, then name it |
| Move | Drag onto another object, or onto the empty space for the top; ↑ ↓ among brothers |
| Remove | 🗑 |
| Pass it to StoryImages | **🖼 For StoryImages…** on an object: choose what to draw below it, **Copy**, then in StoryImages **From StoryWords…** |
| Go back | **↶ Undo**: the last changes of the tree, yours and the chat's, while the window is open |

Each object has its own conversation, saved in the project. The model is sent the last 20 messages of the chat you write
in and the list of the other conversations, which it reads when it needs them.

The chat does what it says without asking: what it changed is listed under its answer. Before it changes the tree a copy
is kept in `.storywords/history/` in the project.

## The two chats

| | Chat below the object | **✦ Assistant** at the side |
|---|---|---|
| About | The open object | The whole project, whatever is open |
| Kept in | `chat/<id>.yaml` | `chat/_project.yaml` |
| Can show an object in the window | No | Yes (“show me the last scene”) |

Both work on the tree in the same way and can read each other's conversations. They can:

- read one object or a whole branch, and search titles and texts;
- create (also before another one), copy, move, **reorder**, rename, change kind, remove;
- rewrite a text or correct one passage of it;
- change a name everywhere: titles and texts, whole words only, with the same capitals.

For example: “put the scene of the gift before the dinner and renumber the scenes”, “call Anna Giulia everywhere”,
“which scenes have no characters?”. One answer is one step of **↶ Undo**. Only one chat is answered at a time.
They cannot draw, make or open projects, or export.

## Telling the scenes

A scene object has the button **Tell the scene**: the assistant writes 50–80 words with the characters, as the audience
reads them. They are kept at the end of the text of the scene, after `Racconto:` (or `Told:`), where you can correct
them. On an object that holds scenes (such as *Scenes*) the button tells all the untold ones.

[StoryPoint](../storypoint/USAGE.md#from-a-story) makes a presentation from the story and draws its scenes.

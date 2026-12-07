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
| Let the chat build the tree | Ask, for example, “split the story into scenes” or “create the characters of this scene” |
| Add by hand | **＋ Inside** or **＋ Beside**, then name it |
| Move | Drag onto another object, or onto the empty space for the top; ↑ ↓ among brothers |
| Remove | 🗑 |
| Pass it to StoryImages | **🖼 For StoryImages…** on an object: choose what to draw below it, **Copy**, then in StoryImages **From StoryWords…** |
| Go back | **↶ Undo**: the last changes of the tree, yours and the chat's, while the window is open |

Each object has its own conversation, saved in the project. The model is sent the last 20 messages of the open object and
the list of the other conversations, which it reads when it needs them.

The chat does what it says without asking: what it changed is listed under its answer. Before it changes the tree a copy
is kept in `.storywords/history/` in the project.

## Telling and drawing the scenes

A scene object has two buttons.

| Button | What it does |
|---|---|
| **Tell the scene** | The assistant writes 50–80 words with the characters, as the audience reads them. They are kept at the end of the text of the scene, after `Racconto:` (or `Told:`), where you can correct them |
| **Draw the scene** | One paid request to the image model: an illustration of the scene made from its text, with the pictures of who and what is in it as references. Write in the box beside it what should be different, and draw it again |

On an object that holds scenes (such as *Scenes*) the buttons tell all the untold ones, or draw all the missing
pictures.

The pictures are kept in a project of [StoryImages](../storyimages/USAGE.md), chosen under **Pictures in**. Draw and
approve the characters and objects there first: they are matched by the names in `Presenti` and `Oggetti` (a group
stands for its members). Each scene is also an item there, under *Scene*, with its chat and earlier pictures; the
latest picture not rejected is the one shown and used. Where the project is looked for: the setting
`StoryImages:Library`; the image model is configured as for StoryImages (`AzureAIFoundry:ImageModelId`).

Rules of the project of pictures that start with another kind of picture, such as `Personaggi e oggetti: …` or
`Fondali: …`, are not applied to scenes.

[StoryPoint](../storypoint/USAGE.md#from-a-story-and-its-pictures) makes a presentation from the story and its
pictures.


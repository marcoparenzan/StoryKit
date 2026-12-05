# StoryImages — Usage

## Install the command

The command `storyimages` can be installed; see [installing the commands](../../USAGE.md#install-as-commands).

## Installation

StoryImages is built and run from this repository. It needs the .NET 11 SDK; the first build also downloads the
Tailwind program (see [USAGE.md](../../USAGE.md#installation)). From the repository root:

```text
dotnet run --project src/StoryImages.Server
```

Then open <http://localhost:5230>. There is no desktop application yet.

### Settings

| Setting (environment form) | Meaning | Default |
|---|---|---|
| `StoryImages:Library` (`StoryImages__Library`) | Folder of the image sets (can also be changed in the window) | `%USERPROFILE%\StoryImages` |
| `StoryImages:Project` (`StoryImages__Project`) | Folder of the project to start with | — |
| `StoryKit:AiConfigFile` | A file with the `AzureAIFoundry` section; `StoryPoint:AiConfigFile` works too | — |
| `RALFAI_CONFIG_PATH` | RalfAI's configuration file or folder, used when no file above is named | — |
| `AzureAIFoundry:ModelId` | The model of the chat | — |
| `AzureAIFoundry:ImageModelId`, `:ImageQuality` | The model that makes pictures; `low`, `medium`, `high` | — |

The services are those of StoryPoint and the same user secrets are read. **Both the chat and every picture cost
money**; words and pictures are sent to the service.

## Using it

| To | Do |
|---|---|
| Choose where the sets are | On the first page, write the full path, **Use this folder** |
| Start from pictures you have | **From a folder…**: the full path, **Look**, tick the characters, choose the reference picture of each, **Create** |
| Start empty | Write a name, **New set** |
| Work on a story | On the first page, **Project**: the full path of its folder, **Use project**; write the style and rules, **Save**. Open a set and press **Add to …** |
| Sort the sets | **Set…** → **Tags**, separated by commas; on the first page click a tag to list only those sets |
| Paste a picture | **Ctrl+V** attaches the picture in the clipboard to the message |
| Capture the screen | **Capture screen…**, choose a screen or window in the browser's list |
| Keep an attached picture without sending it | **use as reference** beside its name |
| Take the poses of another set | **Copy poses…**: names and descriptions are copied; they appear in the chat with **Generate…** |
| Add reference pictures | **＋ Picture**, or **use as reference** under a picture attached in the chat |
| Say what a picture is for | **Set…**: the role (identity, body, clothes, style, pose) and whether it is sent |
| Describe the subject | **Set…**: description, drawing style, rules, size of new pictures |
| Ask in words | Write in the chat, attach files, Enter. The assistant answers and asks for pictures |
| Choose a size | **Size** beside the box, or width and height; or ask for it in words. From 64 to 4096 pixels |
| Make pictures | **Generate…** under a request (or **Generate all**), check what is sent, **Generate** |
| Make one without the assistant | Write the description, a pose name, **Generate…** below |
| Look at a pose | Click its tile: the picture beside the references |
| Keep it | **Approve**: it becomes `poses/<set>-<pose>.png` |
| Not this one | **Reject**; or write what should be different, **Generate again…** |
| Another character like this | Ask in the chat and **Create**, or **Set…** → **A similar set** |
| All approved pictures on one page | **Index sheet**: made from the files themselves |

### What is sent for a picture

The description of the set, the pose, the drawing style, the rules, a line for each reference saying what it is for,
and the reference pictures marked **send** (identity first), then the pictures attached to the request; at most 8.
The confirmation shows all of it. The model draws square, landscape or portrait pictures; the result is fitted into
the size you asked, without cutting it (a size larger than the drawn one is enlarged).

### Checks

A ⚠ on a tile says that the background is not white, that the drawing reaches an edge (something may be cut off) or
that the file changed size. They are made here, without any model.

## Files

Every change is saved at once. **Nothing is ever written in the source folder**, and no picture is deleted: rejected
and replaced pictures are moved under `.storyimages/` in the set. See [FORMAT.md](FORMAT.md). A set changed by
something else is not written over: **Read it again**. One set can be open in one window (**Open it here** takes it).

## Tests

```text
dotnet test --project tests/StoryImages.Tests
```


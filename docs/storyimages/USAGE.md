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
| `StoryImages:Library` (`StoryImages__Library`) | Folder of the projects (can also be changed in the window) | `%USERPROFILE%\StoryImages` |
| `StoryImages:Project` (`StoryImages__Project`) | Project to open at start: its name or full path | — |
| `StoryKit:AiConfigFile` | A file with the `AzureAIFoundry` section; `StoryPoint:AiConfigFile` works too | — |
| `RALFAI_CONFIG_PATH` | RalfAI's configuration file or folder, used when no file above is named | — |
| `AzureAIFoundry:ModelId` | The model of the chat | — |
| `AzureAIFoundry:ImageModelId`, `:ImageQuality` | The model that makes pictures; `low`, `medium`, `high` | — |

The services are those of StoryPoint and the same user secrets are read. **Both the chat and every picture cost
money**; words and pictures are sent to the service.

## Using it

The order of work: a project, its style, the items, their poses, the sprite sheets.

| To | Do |
|---|---|
| Open or start a project | On the first page choose it, or write a name, **New project** |
| Define the style | Description, rules and **＋ Picture** with images that show it, **Save** |
| Set the sizes | **Pictures** (1024 × 1024), **Sprite sheet** (4096 × 4096) and **cell** (512 × 512), **Save** |
| Add a character, background or thing | Name, kind, **Add** |
| Add reference pictures | **＋ Picture** (face, body, a sheet of poses…); the role is changed in **Item…** |
| Say which references are sent | **✓ sent** / **not sent** under each |
| Make poses from a pose sheet | Add it as a reference with role **pose**, then ask in the chat |
| Ask for poses | Write in the chat, Enter; then **Generate…** or **Generate all** |
| Several pictures of a pose | In the confirmation, **Pictures for each** |
| Look at a pose, keep or reject | Click its tile: **Approve**, **Reject**. A pose can keep several |
| Revise one pose | In it, **Discuss in chat**: the chat is about that pose and sends its picture |
| Make the sprite sheets | **Sprite sheets** in an item, or **Sprite sheets of all items** on the project page |
| Paste or capture a picture | **Ctrl+V**, or **Capture screen…**; **use as reference** keeps it without sending |
| Take the poses of another item | **Copy poses…** |
| Items from pictures you already have | **From a folder…** |
| All approved pictures on one page | **Index sheet** |

### What is sent for a picture

The description of the set, the pose, the drawing style, the rules, a line for each reference saying what it is for,
and the reference pictures marked **sent** (identity first) with those of the style of the project, then the pictures
attached to the request; at most 8.
The confirmation shows all of it. The model draws square, landscape or portrait pictures; the result is fitted into
the size you asked, without cutting it (a size larger than the drawn one is enlarged).

### Checks

A ⚠ on a tile says that the background is not white, that the drawing reaches an edge (something may be cut off) or
that the file changed size. They are made here, without any model.

## Files

Every change is saved at once. No picture is deleted: rejected pictures and earlier sprite sheets are moved under
`.storyimages/` in the item. See [FORMAT.md](FORMAT.md). An item changed by something else is not written over:
**Read it again**. One item can be open in one window.

Sprite sheets keep empty cells transparent; the pictures themselves keep their white background.

## Tests

```text
dotnet test --project tests/StoryImages.Tests
```

## Items from StoryWords

In StoryWords press **🖼 For StoryImages…** on a branch and **Copy**. Here, in a project, press **From StoryWords…** and
paste. For each entry choose **new item**, **update** an item you have, or **skip**; an item with the same name is proposed
for update. Updating replaces the description and keeps pictures, references, poses and chat. The hierarchy is kept: a
character of a group, a background of a world. By hand: **Add** on the project page, then **Item…** → **Inside**.

## Pictures from the clipboard or the screen

References and style have **📋 Paste** and **⛶ Capture screen…** beside **＋ Picture**; the chat has the capture button.
**Ctrl+V** gives the picture to the references or the style under the pointer, otherwise to the chat. To take only a part
of the screen, use **Win+Shift+S** and then paste. The role of each reference is chosen under its picture.

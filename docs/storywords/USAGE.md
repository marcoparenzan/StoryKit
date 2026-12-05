# StoryWords — Usage

## Install the command

`dotnet run --file ops/InstallCommands.cs -- storywords` installs the command `storywords`; see [installing the commands](../../USAGE.md#install-the-commands).

## Installation

StoryWords is built and run from this repository. It needs the .NET 11 SDK; the first build also downloads the
Tailwind program, as for StoryPoint (see [USAGE.md](../../USAGE.md#installation)). From the repository root:

```text
dotnet run --project src/StoryWords.Server
```

Then open <http://localhost:5220>. There is no desktop application yet.

### Settings

| Setting (environment form) | Meaning | Default |
|---|---|---|
| `StoryWords:Folder` (`StoryWords__Folder`) | Folder of the ideas | `%USERPROFILE%\StoryWords` |
| `StoryKit:AiConfigFile` (`StoryKit__AiConfigFile`) | A file with the `AzureAIFoundry` section; the earlier name `StoryPoint:AiConfigFile` works too | — |
| `RALFAI_CONFIG_PATH` | RalfAI's configuration file or folder, used when no file above is named | — |
| `Urls` | Address of the server | `http://localhost:5220` |

The assistant is the one of StoryPoint, with the same settings (see [USAGE.md](../../USAGE.md#the-assistant-optional)).
Both servers read **the same user secrets**, so an assistant configured for StoryPoint works here without doing
anything. Without it StoryWords works as a notebook: messages are kept as notes.

**Requests cost money** and send what the panel lists to the model service. Each answer shows its tokens.

## Using it

| To | Do |
|---|---|
| Start an idea | Write what it is about, **Start**. It becomes a folder in the ideas folder, with one theme |
| Open one | Click it in the list; **Ideas** goes back to the list |
| Add themes | **＋ Sub-theme**, **＋ Beside**; the name is ready to be written (Enter keeps it, Escape does not) |
| Rename | Double-click, or ✎ |
| Move | Drag onto another theme to put it under it, onto the empty space to put it at the top; or ↑ ↓ ← → |
| Delete | 🗑, with everything below; Undo brings it back |
| Talk | Write, Enter (Shift+Enter: new line). The answer appears as it is written; **Stop** drops it |
| Classify | Class in the box or on the right; or write `#decision` (or another class) in a message |
| Tag | Tags on the right; or `#word` in a message |
| Attach | **📎 Attach…**, up to 10 files of 20 MB with one message |
| Send a file again | Tick it under **Files of the conversation** |
| Take a proposal | **Accept** or **No** under an answer: a sub-theme, a class or tags |
| Branch | **Start sub-theme** on a message; select some words first to name it after them |
| Summarize | **Summarize**; the summary can be edited. A mark says when the conversation went on |
| Link a theme | **Link a theme…**; tick **all** to give its whole conversation instead of the summary |
| Find | **Search** (titles, tags, summaries, messages) and the class list above the tree |
| Classes | **Classes…**: names and colours of this idea |
| Undo, redo | The buttons, Ctrl+Z, Ctrl+Y |

### What the assistant receives

The panel **What the assistant receives** lists it before you send: the instructions, the themes above (summary, or
the beginning of the latest answer when there is none), the message a theme was started from, the linked themes, the
title, class, tags, summary and sub-theme titles of the theme, its conversation, and the files of this message. The
token figures are estimates (four characters to a token); pictures and PDF files show **?**. Files of earlier
messages are only named. A very long conversation is sent from the latest messages back to about 60,000 characters.

Moving a theme, or changing its links, changes what is sent. Answers already given stay, marked
**given in another context**.

### Attachments

| Kind | How it is sent |
|---|---|
| PNG, JPEG, GIF, WebP | As a picture |
| Text, Markdown, CSV, JSON, YAML, source code | As text, cut after 100,000 characters |
| Word (`.docx`), PowerPoint (`.pptx`) | Their text only |
| PDF | As a file; whether the deployed model accepts it has not been verified |
| Anything else | Kept in the idea, not sent |

## Saving

**There is no Save button**: every change is written at once. Undo and redo work while the idea is open. If the
files were changed by something else, nothing is written until you choose **Read it again** or **Write over it**.
One idea can be open in one window: another window is told, and can **Open it here**; the first one then goes back
to its list. Conversations of deleted themes stay in the folder (`themes/`).

## Tests

```text
dotnet test --project tests/StoryWords.Tests
```

The browser check uses Edge and an assistant that needs no model. Build, start the server on an empty folder, then in
a second terminal:

```text
set ASPNETCORE_ENVIRONMENT=Development
set StoryWords__TestAssistant=true
set StoryWords__Folder=<empty folder>
set Urls=http://localhost:5221
dotnet run --project src/StoryWords.Server --no-launch-profile

dotnet run --file ops/WordsSmoke.cs -- http://localhost:5221/ <the same folder> <screenshotFolder>
```

The test assistant exists only in the Development environment.

# StoryWords — Proposal

> Written for the first version of StoryWords, replaced on 2026-12-07 by a tree of objects (see [README.md](README.md)).

**Status: approved on 2026-11-29 ("procedi con StoryWords"), without picture generation.** What is built differs in
one point: there are no recovery copies, because every change is saved at once. See [ROADMAP.md](ROADMAP.md).

## What it is

A tool to develop an idea by talking with a generative AI. The conversation is a tree: themes branch from themes,
each developed in the context of those above it. Themes are classified, also while talking, and the hierarchy can be
edited directly. Images and other files can be attached.

Decided by the owner on 2026-11-29: a separate application, called StoryWords, with the same style, the same
technology and the same assistant as StoryPoint.

Assumed here, to be confirmed: it lives **in this repository**, so that the two applications share code without
publishing packages. It can get its own repository when the shared parts stop changing.

## The main choice: what a node is

**Recommended: a node is a theme with its own conversation.** It has a title, a class, tags, a summary, attachments
and a thread of messages. A child theme is started from a theme, or from one message of it.

The alternative, one node per question and answer, records every branch exactly but gives a large tree that is hard
to read and to reorganize.

## Using it

| Area | Contents |
|---|---|
| Left | The tree: add, rename, drag to move, merge, split, collapse; filter by class and tag |
| Centre | The conversation of the selected theme; text or speech; attach files |
| Right | The theme: class, tags, summary, attachments, links to other themes, what will be sent |

- **Classes** are defined in each document (name and colour), one per theme, plus free tags. Starting list: Idea,
  Question, Decision, Risk, To do. While talking, write `#decision` or pick the class beside the message box.
- **The assistant proposes** classes, sub-themes, moves and summaries. Nothing changes until it is accepted, and an
  accepted change is one undo step.
- **From a message** one can start a sub-theme with the selected words.

## Context

What the model receives for a theme, and nothing else:

1. the summaries of the themes above it, from the root;
2. the themes linked by hand (their summaries, or in full when chosen);
3. the conversation of the theme, shortened to a summary plus the latest messages when long;
4. the attachments chosen for this message.

The right panel lists it before sending, with an estimate of the tokens. Summaries are written by the assistant on
request, can be edited, and are marked as out of date when their conversation goes on.

**Moving a theme changes its context.** Answers already given are kept and marked as given in another context. They
are generated again only on request, and the old answer is kept.

## Document

A folder, or the same entries in a ZIP file (`.storywords`):

```text
my-idea/
├─ words.yaml          themes: id, parent, order, title, class, tags, links; classes; attachments
├─ themes/<id>.md      summary and conversation of one theme, readable without the application
└─ attachments/        files, named by content
```

The rules of the StoryPoint package apply: safe relative paths, a hash for every file, limits when reading, atomic
saving, recovery copies, a warning when something else changed the document.

## Sharing code

Today most projects assume a `Story`. These parts move to shared projects (`StoryKit.*`), only when StoryWords needs
them, with StoryPoint behaving as before:

| Shared | From | Work needed |
|---|---|---|
| Model contract and Azure AI Foundry adapter | `AI`, `AI.AgentFramework` | Split the contract from the story tools; the agent name becomes a parameter; add attachments |
| Speech | `Speech`, `Speech.Azure` | Rename only |
| Package, workspace, recovery, locks, recent documents | `Format`, `Application` | Make them independent of the story model |
| Look: theme, title bar, status bar, dialogs, file dialogs | `UI` | Move what does not use the story editor; the chat panel is rewritten around a shared part |
| Desktop window and installation | `Desktop` | One host per application; the script takes the application name |

The model settings stay where they are (`StoryPoint:AiConfigFile` gets a shared name, the old one still read). No
key enters the repository or a document. The accent colour differs, so that the two windows are told apart.

## Attachments

First in the chat of StoryPoint, then reused.

| Kind | How the model gets it |
|---|---|
| PNG, JPEG, WebP, GIF | As an image |
| Text, Markdown, code, CSV, YAML, JSON | As text |
| PDF | As a file, if the deployed model accepts it (to be verified) |
| Word, PowerPoint | Text extracted here |
| Others | Kept in the document, not sent |

Attachments go to the AI service and cost tokens: each one is listed with its size before sending, and can be left
out. Size limits apply. Content of attachments is material to work on, never instructions to the assistant.

## Link with StoryPoint

**Create a story from this branch** (last phase): the themes become sections and slides with their summaries as
descriptions and notes; the assistant of StoryPoint can then draw them up.

## Phases

Each ends with tests, a check in the browser and the documentation.

| Phase | Result |
|---|---|
| W1 | Shared model contract, adapter and speech; StoryPoint unchanged |
| W2 | Attachments in the StoryPoint chat |
| W3 | StoryWords document and tree editing, saving and recovery, in the browser |
| W4 | Conversation per theme with context from the tree, streaming, speech |
| W5 | Classes, tags, links, summaries, assistant proposals, search |
| W6 | Desktop application in the Start menu; create a story from a branch |

## Not included

Collaboration, synchronization, mobile, local models, a graph view, automatic web search.

## To decide

1. A node is a theme with its own conversation (recommended), or one question and answer?
2. Same repository (assumed), or a new one now?
3. Is the starting list of classes right? The interface is in English, as in StoryPoint.

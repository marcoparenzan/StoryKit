# StoryWords — Architecture (as implemented)

## Projects

| Project | Role | References |
|---|---|---|
| `StoryWords.Core` | Immutable idea, commands, invariants, the document (YAML and Markdown), the session, what the model is told, the requests to it | StoryKit.Packages, StoryKit.AI |
| `StoryWords.UI` | `IdeaController`, Blazor components, a small JavaScript module, style sheet | Core, StoryKit.UI |
| `StoryWords.Server` | Blazor Server host, loopback only | UI, StoryKit.AI.AgentFramework |

Shared with StoryPoint:

| Project | Contents |
|---|---|
| `StoryKit.Packages` | Files of a document in a folder or ZIP (safe paths, limits, atomic writes, no links), strict YAML, documents folder, locks |
| `StoryKit.AI` | Assistant contract (`IAssistant`, streamed events), attachments turned into model content |
| `StoryKit.AI.AgentFramework` | Microsoft Agent Framework orchestration, Azure AI Foundry adapter, external settings file |
| `StoryKit.UI` | Colours, controls, title bar, status bar and dialogs (`kit.css`), the Tailwind build step, `Modal` |

## Flow of a change

```text
browser ─> IdeaController ─> commands ─> IdeaSession.Execute ─> validate ─> new Idea ─> IdeaSession.Save
```

Every change is saved at once. Before writing, the session compares what is stored with what it last saw (structure
and conversation files) and refuses to write over a change made outside.

## A message

```text
draft + files ─> commands (files, message, #class, #tags) ─> ContextBuilder ─> IdeaAssistant ─> IAssistant
                                                                              proposals <── tools
answer ─> AddMessage, with the context it was given in
```

- `ContextBuilder` is a pure function from the idea to the instructions, the conversation and the list shown to the
  person; the preview uses the same function.
- Tools only collect **proposals**. A proposal becomes a command when accepted. Proposals are not stored.
- One request at a time per window. The answer goes to the theme it was asked in, also if another is shown.
- `Idea.ContextOf` is the path of a theme and its links; an answer keeps it, which shows later that the theme moved.
- Attachments, summaries and the content of files are marked as material, never as instructions.

## Choices

- **A node is a theme with its conversation**, not one question and answer.
- **No save button and no recovery copies**: a conversation must not be lost, and writing at once makes recovery
  unnecessary. StoryPoint keeps explicit saving.
- **Text on disk is Markdown**, one file per theme, so that an idea outlives the application.
- Speech is shared (`StoryKit.Speech`); StoryWords does not use it yet.

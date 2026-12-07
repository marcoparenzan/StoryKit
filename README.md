# StoryKit

Tools to turn an idea into an illustrated story, with the help of generative AI and with the person in charge of every
step. C#, .NET 11, Blazor. One repository, three applications.

| Application | What it is for | Command | Documents |
|---|---|---|---|
| **StoryWords** | Write a story as a tree of objects: story, scenes, sprites; the chat builds it | `storywords` | [docs/storywords](docs/storywords/README.md) |
| **StoryImages** | Characters, objects and backgrounds: reference pictures, poses, generation, approval | `storyimages` | [docs/storyimages](docs/storyimages/README.md) |
| **StoryPoint** | Compose and present: slides, comic-like pages, animations, scripts, PDF and PowerPoint | `storypoint` | [docs/storypoint](docs/storypoint/USAGE.md) |

```text
idea ─ StoryWords ─> story and storyboard ─ StoryImages ─> pictures ─ StoryPoint ─> presentation, pages, PDF
```

The `StoryKit.*` projects are the libraries the three applications share.

## Where it is going

**Every tool is meant to be deployed in two ways:**

1. **On the web**, as an Azure App Service web app, with the person's files on an Azure Storage share mounted in the app.
2. **On the desktop**, as a Blazor Hybrid application.

| Application | Local server (browser) | Desktop (Blazor Hybrid) | Azure web app |
|---|---|---|---|
| StoryPoint | yes | yes, Windows | not yet |
| StoryWords | yes | not yet | not yet |
| StoryImages | yes | not yet | not yet |

**Do not put the servers on the internet as they are.** They are built for one user on one machine: no authentication,
remote callers refused, and a configured model service is paid by whoever holds the key. See [ROADMAP.md](ROADMAP.md).

Linking the three applications (one storyboard file, drawing the scenes, building the slides) is designed and **not
built yet**: see [docs/storywords/DESIGN.md](docs/storywords/DESIGN.md).

## Documents

| Document | Contents |
|---|---|
| [docs/PRINCIPLES.md](docs/PRINCIPLES.md) | Why StoryKit exists: consistency belongs to the project |
| [USAGE.md](USAGE.md) | Installation first: prerequisites, build, run, configure |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Applications, shared libraries, deployment |
| [ROADMAP.md](ROADMAP.md) · [OPENPOINTS.md](OPENPOINTS.md) | What is planned, what is missing or not tested |
| [AGENT-PROMPT.md](AGENT-PROMPT.md) | Everything a person or an AI agent needs to work on the code |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Owner decisions that override earlier documents |
| [docs/specs/Prompt-completo.md](docs/specs/Prompt-completo.md) | StoryPoint requirements (Italian) |

## Licence

MIT, Copyright (c) 2026 Marco Parenzan. The fonts in `assets/fonts` are DejaVu, under their own
[licence](assets/fonts/LICENSE_DEJAVU). Speech input uses the **Azure Speech SDK, under Microsoft's proprietary licence
terms** (not open source). About other dependencies see
[docs/storypoint/OPENPOINTS.md](docs/storypoint/OPENPOINTS.md#dependencies).

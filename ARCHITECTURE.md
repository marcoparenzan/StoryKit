# StoryKit — Architecture

## Applications and layers

Each application is a set of projects under `src/`, prefixed with its name: a core without Blazor, a `UI` Razor
component library and a `Server` host. StoryPoint also has a `Desktop` host (.NET MAUI Blazor Hybrid).

```text
StoryWords.Server    StoryImages.Server    StoryPoint.Server    StoryPoint.Desktop
      │                     │                     └──────┬──────────┘
StoryWords.UI        StoryImages.UI                StoryPoint.UI
      │                     │                            │
StoryWords.Core      StoryImages.Core              StoryPoint.* libraries
      └─────────────────────┴────────────────────────────┘
                 StoryKit.* (shared, depend on no application)
```

- [StoryPoint](docs/storypoint/ARCHITECTURE.md), including the list of the shared `StoryKit.*` projects
- [StoryWords](docs/storywords/ARCHITECTURE.md)
- [StoryImages](docs/storyimages/ARCHITECTURE.md)

Rules that hold for all: only `UI` projects and hosts know about Blazor; documents are folders of readable files (YAML,
Markdown, pictures); assistants only propose changes and have no file or shell tools; credentials are configuration.

## Deployment targets

The goal is that **every application runs both as an Azure web app and as a Blazor Hybrid application** from the same
UI library. Today: local servers for the three, a Windows desktop host for StoryPoint.

| Concern | Today | Needed for an Azure web app | Needed for Blazor Hybrid |
|---|---|---|---|
| Files | A local folder set by configuration | An Azure Storage share mounted in the app and used as that folder, one folder per user | Local folder, system dialogs |
| Users | One, no authentication, loopback only | Authentication, separation of users, remote access allowed | One |
| Concurrency | Locks designed for one machine | Check locks and file watching on the mounted share; one instance at first | — |
| Keys and cost | Local configuration | Managed secrets, limits per user | The person's own configuration |
| Scripts (StoryPoint) | A limited process, **not a sandbox** | Disabled, or run in real isolation | As today |
| Speech | Browser microphone | The same, over HTTPS | Native capture |

None of the web column is built or tried.

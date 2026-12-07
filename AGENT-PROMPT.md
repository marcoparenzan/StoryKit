# StoryKit — Brief for a person or an AI agent working on this code

Read this file first. It is meant to be complete: what the product is, the rules, how the code is organised, how to
verify work and what comes next.

## 1. Product

StoryKit turns an idea into an illustrated story with the help of generative AI, leaving every decision to the person.

| Application | Purpose | State |
|---|---|---|
| StoryWords | Ideas developed in a tree of conversations; the story and, later, the storyboard | Works in the browser |
| StoryImages | Sets of pictures of characters, objects and backgrounds: references, poses, generation, approval | Works in the browser; a redesign is written, not built |
| StoryPoint | Editor and player of presentations and visual stories: slides of any size, comic-like pages, semantics, animations, scripts, AI chat, PDF and PowerPoint | Works in the browser and as a Windows desktop application |

**Deployment goal for all three:** an Azure App Service web app with an Azure Storage share mounted in the app, or a
Blazor Hybrid application, from the same `UI` library. See [ARCHITECTURE.md](ARCHITECTURE.md#deployment-targets).
Design new code for both: file access, dialogs, audio and windows behind interfaces the hosts implement; no assumption
of a single user in new storage code; no paths of one computer.

**The path between the applications** (storyboard, drawing the scenes, building the slides) must be functions of the
applications, never external scripts. Design: [docs/storywords/DESIGN.md](docs/storywords/DESIGN.md).

The principle that decides between designs: **what keeps the work consistent belongs to the project, as the person's
files**, not to a model or a chat service ([docs/PRINCIPLES.md](docs/PRINCIPLES.md)).

## 2. Rules of the owner

- All code in C#. JavaScript only as small interop modules where only the browser can do the job. PySharp is a
  scripting language offered to users.
- Talk to the owner in Italian. Code, comments, documentation, commit messages and file names in English.
- `net11.0` only; no multi-targeting. The one exception is the desktop host, `net11.0-windows10.0.19041.0`.
- Licence MIT, Copyright (c) 2026 Marco Parenzan.
- No paths of one computer in the repository. Personal build folders go in `Directory.Build.local.props`.
- No loose scripts: the repository holds the code base, its tests, assets and documentation.
- A change in the content of a package needs a new version.
- Do not publish, push, install global tools or workloads, or add a dependency with a commercial, dual or
  revenue-threshold licence without asking.
- Never delete the person's files: move them aside and say so.
- Credentials never in the repository, in documents, in client code or in logs. Never invent endpoints or keys.
- Requests to real services cost money: say how many and ask first.
- Report faithfully: what failed, was skipped or not tested. Do not say an interface works without having opened it.
- Keep README, USAGE (installation first), ARCHITECTURE, ROADMAP and OPENPOINTS current in the same commit as the code.

## 3. Code

- Solution `StoryKit.slnx`; projects in `src/`, tests in `tests/`, fonts in `assets/`, documents in `docs/`.
- `StoryKit.*`: shared libraries (packages and strict YAML, AI contracts and adapter, UI look, speech, highlighting, C#
  scripting). They depend on no application.
- `StoryPoint.*`, `StoryWords.*`, `StoryImages.*`: the applications. Only `UI` and hosts reference Blazor.
- Details: [docs/storypoint/ARCHITECTURE.md](docs/storypoint/ARCHITECTURE.md),
  [StoryWords](docs/storywords/ARCHITECTURE.md), [StoryImages](docs/storyimages/ARCHITECTURE.md).
- Formats: [story](docs/format/FORMAT.md), [ideas](docs/storywords/FORMAT.md),
  [image projects](docs/storyimages/FORMAT.md). Formats are versioned; reading is strict and reports where it fails.
- StoryPoint changes documents only through commands (undoable, atomic); the AI and scripts use the same ones.
- Scripts run on request only, after consent, in a limited process that is **not** a sandbox.
- Model clients are made by `RalfAI.Providers`; the applications do not use RalfAI's agent engine, which has file and
  shell tools.

## 4. Verify

```text
dotnet build StoryKit.slnx
dotnet test --solution StoryKit.slnx --no-build
```

Warnings are errors. Tests use fake models; tests against real services are skipped unless configured
(`STORYPOINT_IMAGE_CONFIG`, `STORYPOINT_SPEECH_CONFIG`) and cost money. Run them with `RALFAI_CONFIG_PATH` unset.
To try an interface without services, start a server in the Development environment with its test models (for
example `StoryImages__TestModels=true`) and empty data folders. Then look at it in a browser.

Installation and configuration: [USAGE.md](USAGE.md). Three packages are not public yet.

## 5. Next work

[ROADMAP.md](ROADMAP.md), in this order unless the owner says otherwise: the storyboard format; drawing the scenes in
StoryImages; building the presentation in StoryPoint; editing in StoryWords; hybrid hosts; web deployment.

## 6. Requirements and decisions

[docs/specs/Prompt-completo.md](docs/specs/Prompt-completo.md) (Italian) specifies StoryPoint.
[docs/DECISIONS.md](docs/DECISIONS.md) overrides it and every earlier document. The `PROPOSAL.md` files are history.

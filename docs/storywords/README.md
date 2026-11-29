# StoryWords

A tool to develop an idea by talking with a generative AI. The idea is a tree of themes; each theme has its own
conversation, developed in the context of the themes above it. Themes are classified and tagged, also while talking,
the tree is edited directly, and pictures and documents can be attached. The assistant proposes sub-themes, classes
and tags, which the person accepts or not.

**Status: first version, in the browser.** The same technology, look and assistant as StoryPoint, in this repository.

```text
dotnet run --project src/StoryWords.Server
```

Then open <http://localhost:5220>.

| Document | Contents |
|---|---|
| [USAGE.md](USAGE.md) | Installation, use, saving, tests |
| [ARCHITECTURE.md](ARCHITECTURE.md) | The architecture as implemented |
| [FORMAT.md](FORMAT.md) | The document: YAML structure, Markdown conversations |
| [ROADMAP.md](ROADMAP.md) · [OPENPOINTS.md](OPENPOINTS.md) | What is done, what is missing, what is not tested |
| [PROPOSAL.md](PROPOSAL.md) | The proposal it comes from |

Licence: MIT, Copyright (c) 2026 Marco Parenzan.

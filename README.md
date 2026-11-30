# StoryPoint

A programmable editor for presentations and visual stories: slides with their own sizes, comic-like page composition,
semantic objects, animations, scripting and an AI chat. C#, .NET 11, Blazor.

**Status: phases 1 to 7, in two hosts.** There are a single-slide editor, a sections view, descriptions and notes,
object meaning, search, rules, presentation mode with animations and transitions, a page view with PDF export, pages
composed by hand from slides of other documents,
protection of unsaved work, an AI chat that edits the document (typed or spoken) and draws pictures on request, C#
and Python scripts run on request and PowerPoint import and export. The same editor runs in the browser (Blazor Server) and in a Windows
desktop application (.NET MAUI). See [ROADMAP.md](ROADMAP.md) and [OPENPOINTS.md](OPENPOINTS.md).

**Scripts are not sandboxed:** they run with your rights, after you have seen the code and agreed.

```text
dotnet run --project src/StoryPoint.Server
```

Then open <http://localhost:5210>. For the desktop application (needs the `maui-windows` workload):

```text
dotnet run --project src/StoryPoint.Desktop
```

| Document | Contents |
|---|---|
| [USAGE.md](USAGE.md) | Installation, running, using the editor, tests |
| [ARCHITECTURE.md](ARCHITECTURE.md) | The architecture as implemented |
| [docs/format/FORMAT.md](docs/format/FORMAT.md) | The YAML document format, with a [sample](docs/format/sample/story.yaml) |
| [ROADMAP.md](ROADMAP.md) · [OPENPOINTS.md](OPENPOINTS.md) | What is done, what is missing, what is not tested |
| [docs/DECISIONS.md](docs/DECISIONS.md) | Owner decisions that override earlier documents |
| [docs/storywords/README.md](docs/storywords/README.md) | **StoryWords**, the second application of this repository: ideas developed in a tree of conversations |
| [docs/storyimages/README.md](docs/storyimages/README.md) | **StoryImages**, the third application: image sets of characters with reference pictures and poses |
| [Prompt-completo.md](Prompt-completo.md) | Requirements (Italian) |
| [AGENT-PROMPT.md](AGENT-PROMPT.md) · [docs/PROPOSAL.md](docs/PROPOSAL.md) | Working method and the approved proposal |

Licence: MIT, Copyright (c) 2026 Marco Parenzan. The fonts in `assets/fonts` are DejaVu, under their own
[licence](assets/fonts/LICENSE_DEJAVU). Speech input uses the **Azure Speech SDK, under Microsoft's proprietary
licence terms** (not open source). The other direct runtime packages are MIT: YamlDotNet, HarfBuzzSharp, TextMateSharp,
Onigwrap, SkiaSharp, BlazorMonaco (with the Monaco editor), CodeSharp, PySharp, Roslyn, Microsoft Agent Framework and the Open XML SDK. About their dependencies see
[OPENPOINTS.md](OPENPOINTS.md#dependencies).

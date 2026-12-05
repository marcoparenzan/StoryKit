# Owner decisions

Later decisions override earlier documents, including `Prompt-completo.md`.

| Date | Decision | Effect |
|---|---|---|
| 2026-11-28 | All code in C#. | Application, tests, samples and tooling are C#. JavaScript only as small browser interop modules (accepted with the approval below). |
| 2026-11-28 | The native format is **YAML**, not XML with XSD. | Replaces the XML requirement of §2 and §17–§18. The main file is `story.yaml`; validation is done in C# with line and column. Folder and ZIP rules of §2 are unchanged. |
| 2026-11-28 | Scripting: CodeSharp contract, C# scripting. | CodeSharp has no C# implementation yet, so the adapter is written in `StoryPoint.Scripting.CSharp` (phase 6). The Science repositories are not modified. |
| 2026-11-28 | Proposal approved ("vai"). | Phase 1 starts. D2–D6 are still open and are asked again in the phase that needs them. |
| 2026-11-28 | D3, PDF library: **SkiaSharp** (MIT). Taken from "procedi" in answer to the recommendation. | Phase 4 uses it in `StoryPoint.Export.Pdf`. PDFsharp 6.5+, iText and QuestPDF are not used. |
| 2026-11-28 | D6, AI provider: **Azure AI Foundry** with the GPT deployment named in the owner's configuration file (`gpt-6.1-sol`). | Phase 5 uses it through the Responses interface. Only the `AzureAIFoundry` section of that file is read; the OpenAI and Anthropic keys in it are not used. |
| 2026-11-28 | D4, script isolation: **separate process with time and memory limits, and consent before running**. Taken from "procedi" in answer to the proposal. | Phase 6. It does not protect files or the network; an AppContainer sandbox is a later step. |
| 2026-11-28 | D2: **Azure Speech SDK accepted** ("nessun problema con la 1"), although its licence is Microsoft proprietary. | Used only by `StoryPoint.Speech.Azure`. Its distribution terms apply if the application is distributed. |
| 2026-11-28 | D5: **MAUI workload approved** ("vai anche con D5"). | `maui-windows` may be installed; the desktop host starts. |
| 2026-11-28 | Desktop target framework (consequence of D5). | `StoryPoint.Desktop` targets `net11.0-windows10.0.19041.0`, which MAUI requires: a single target, no multi-targeting. All other projects stay on `net11.0`. |
| 2026-11-29 | Free composition in XY is **another document**, not a mode of the page view: slides of paper size into which slides of other documents are imported. | The page view keeps flow and grid. Copied slides are objects of a slide. |
| 2026-11-29 | Imported slides are **copies with "Update from original"** ("la terza è perfetta"), not live links. | The document is self-contained and remembers the original. |
| 2026-11-29 | The tool for developing ideas in a tree of conversations is **a separate application, StoryWords**, with the same style, technology and assistant. | [Proposal](storywords/PROPOSAL.md). |
| 2026-11-29 | StoryWords **approved** ("lasciamo le immagini. Procedi con StoryWords"): no picture generation in it. | The recommended choices of the proposal apply: a node is a theme with its conversation, same repository, the starting classes. |
| 2026-11-30 | A third application, **StoryImages**, to develop character sets and image references over a folder of pictures, "a tool like StoryPoint". | [Proposal](storyimages/PROPOSAL.md), waiting for approval. |
| 2026-11-30 | The existing pictures are a result: **StoryImages generates new ones in another folder**. | The source folder is only read; a set has its own folder with copies of the references. |
| 2026-12-01 | StoryImages: **describe in a chat, attach, choose sizes, make other images and similar characters; a folder of image sets with pose pictures.** | Taken as the go-ahead to build. Paid requests still need permission. |
| 2026-12-01 | **Generic, independent libraries are `StoryKit.*`.** | Moved: speech, highlighting, C# scripting, recent documents; one image maker replaces StoryPoint's own. Names in earlier rows are the old ones. |
| 2026-12-05 | The applications **use RalfAI**: its model client factory (`RalfAI.Providers`, from the local feed, built for net11.0 since 1.0.6-net11-preview.1) and its configuration file (`RALFAI_CONFIG_PATH`). | Asked by the owner. RalfAI's `AgentEngine` is not used inside the applications: it has file and shell tools, while their assistants may only propose changes. Pictures still go through `StoryKit`'s image maker. |
| 2026-12-05 | Each application is also a **command** (global .NET tool): `storypoint`, `storywords`, `storyimages`. | Asked by the owner, who prefers the command line to icons. |
| 2026-12-05 | The steps from idea to presentation (storyboard, drawing the scenes, building the slides) are **functions of the applications**, not external scripts. | Asked by the owner. See storywords/DESIGN.md. |

The same file has Azure Speech settings: only its `AzureSpeech` section is read, for speech input.

PySharp is offered as the second scripting language, as §17 requires.
